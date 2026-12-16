using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Search.SearchFixtures;

namespace SotoLabs.Tests.Explorer.Search;

public class FileIndexServiceTests
{
    private readonly InMemoryFileSystem fs = Workspace();
    private readonly InMemoryIndexStore store = new();

    [Fact]
    public async Task Builds_persists_and_reports_ready()
    {
        var index = new FileIndexService(fs, store);
        Assert.Equal(IndexState.NotIndexed, index.Status("dev").State);
        var progress = index.StartBuild("dev", new IndexBuildOptions { Exclusions = ["node_modules"], BatchSize = 3 });
        Assert.True(index.IsBuilding("dev") || !progress.Running);
        await progress.Completion;

        Assert.False(progress.Running);
        Assert.False(progress.Cancelled);
        Assert.Equal(1, progress.Excluded);
        var status = index.Status("dev");
        Assert.Equal(IndexState.Ready, status.State);
        Assert.True(status.Usable);
        Assert.True(status.Complete);
        Assert.Equal(1, store.Saves);

        var loaded = index.GetEntries("dev")!;
        Assert.Equal(status.Count, loaded.Count);
        Assert.Contains(loaded.Entries, e => e.Path == "Projects/SotoLabs/src/Program.cs" && e.Size > 0 && e.ModifiedMs == BaseTime);
        Assert.Contains(loaded.Entries, e => e.Path == "web/node_modules" && e.IsDirectory);
        Assert.DoesNotContain(loaded.Entries, e => e.Path.Contains("left-pad"));
        Assert.Equal(["node_modules"], loaded.Exclusions);
        Assert.True(loaded.ExcludesPath("web/node_modules/left-pad"));
        Assert.False(loaded.ExcludesPath("web"));
        var i = loaded.Entries.ToList().FindIndex(e => e.Name == "Program.cs");
        Assert.Equal("program.cs", loaded.NameLower(i));
        Assert.Equal("projects/sotolabs/src/program.cs", loaded.PathLower(i));
    }

    [Fact]
    public async Task A_new_service_restores_from_the_store()
    {
        var first = new FileIndexService(fs, store);
        await first.StartBuild("dev", new IndexBuildOptions { Exclusions = [] }).Completion;
        var original = first.GetEntries("dev")!;

        var second = new FileIndexService(fs, store);
        await second.InitializeAsync();
        Assert.Equal(IndexState.Ready, second.Status("dev").State);
        Assert.Null(second.GetEntries("dev"));
        var restored = await second.LoadAsync("dev");
        Assert.NotNull(restored);
        Assert.Equal(original.Entries.Select(e => (e.Path, e.IsDirectory, e.Size, e.ModifiedMs)),
            restored!.Entries.Select(e => (e.Path, e.IsDirectory, e.Size, e.ModifiedMs)));
        Assert.Equal(original.BuiltAt, restored.BuiltAt);
    }

    [Fact]
    public void Pack_and_unpack_round_trip_including_unknown_metadata_and_shared_parents()
    {
        var entries = new List<FileEntry>
        {
            new("r", "", "dir", true),
            new("r", "dir", "a.txt", false) { Size = 10, ModifiedMs = 123 },
            new("r", "dir", "b.txt", false),
            new("r", "dir", "c.txt", false) { MetadataError = true },
            new("r", "dir/sub", "ünïcode 文件.md", false) { Size = 0, ModifiedMs = 5 },
        };
        var packed = FileIndexService.Pack(new IndexedLocation("r", entries, 42, true, 0, 1, ["bin"]));
        Assert.Equal(5, packed.Count);
        Assert.Equal("dffff", packed.Kinds);
        var back = FileIndexService.Unpack(packed);
        Assert.Equal(entries.Select(e => (e.Path, e.IsDirectory, e.Size, e.ModifiedMs, e.MetadataError)),
            back.Entries.Select(e => (e.Path, e.IsDirectory, e.Size, e.ModifiedMs, e.MetadataError)));
        Assert.Same(back.Entries[1].ParentPath, back.Entries[2].ParentPath);
        Assert.Equal(42, back.BuiltAt);
        Assert.Equal(1, back.Excluded);
        Assert.Equal(["bin"], back.Exclusions);
    }

    [Fact]
    public void Unpack_of_an_empty_index()
    {
        var back = FileIndexService.Unpack(new IndexRecord { RootId = "r" });
        Assert.Equal(0, back.Count);
    }

    [Fact]
    public async Task Errors_make_the_index_incomplete()
    {
        fs.Deny("dev", "Scripts");
        var index = new FileIndexService(fs, store);
        var progress = index.StartBuild("dev");
        await progress.Completion;
        Assert.Equal(1, progress.Errors);
        var status = index.Status("dev");
        Assert.False(status.Complete);
        Assert.Equal(1, status.Errors);
    }

    [Fact]
    public async Task Old_indexes_are_stale()
    {
        var index = new FileIndexService(fs, store);
        await index.StartBuild("dev").Completion;
        index.Now = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (long)FileIndexService.StaleAfter.TotalMilliseconds + 1000;
        var status = index.Status("dev");
        Assert.Equal(IndexState.Stale, status.State);
        Assert.True(status.Usable);
    }

    [Fact]
    public async Task Top_level_changes_are_detected_as_stale()
    {
        var index = new FileIndexService(fs, store);
        await index.StartBuild("dev").Completion;
        Assert.False(await index.CheckStaleAsync("dev"));
        fs.AddFile("dev", "new-file.txt", "x");
        var changed = new List<string>();
        index.Changed += changed.Add;
        Assert.True(await index.CheckStaleAsync("dev"));
        Assert.Equal(IndexState.Stale, index.Status("dev").State);
        Assert.Equal(["dev"], changed);

        // Rebuilding clears it.
        await index.StartBuild("dev").Completion;
        Assert.Equal(IndexState.Ready, index.Status("dev").State);
    }

    [Fact]
    public async Task Cancelling_a_rebuild_keeps_the_previous_index()
    {
        var index = new FileIndexService(fs, store);
        await index.StartBuild("dev").Completion;
        var before = index.GetEntries("dev");

        var gated = new GatedFileSystem(fs);
        var second = new FileIndexService(gated, store);
        await second.InitializeAsync();
        var progress = second.StartBuild("dev");
        Assert.Equal(IndexState.Building, second.Status("dev").State);
        second.CancelBuild("dev");
        gated.Release();
        await progress.Completion;
        Assert.True(progress.Cancelled);
        Assert.Equal(IndexState.Ready, second.Status("dev").State);
        Assert.NotNull(await second.LoadAsync("dev"));
        Assert.Equal(1, store.Saves);
        Assert.NotNull(before);
    }

    [Fact]
    public async Task Remove_and_clear_forget_indexes()
    {
        var index = new FileIndexService(fs, store);
        await index.StartBuild("dev").Completion;
        await index.StartBuild("docs").Completion;
        var version = index.Version;

        await index.RemoveAsync("dev");
        Assert.Equal(IndexState.NotIndexed, index.Status("dev").State);
        Assert.Null(index.GetEntries("dev"));
        Assert.Null(await store.LoadAsync("dev"));
        Assert.True(index.Version > version);

        await index.ClearAllAsync();
        Assert.Empty(index.IndexedRoots);
        Assert.Empty(await store.ListAsync());
    }

    [Fact]
    public async Task Never_stores_file_contents()
    {
        var index = new FileIndexService(fs, store);
        await index.StartBuild("dev").Completion;
        var record = await store.LoadAsync("dev");
        Assert.DoesNotContain("TODO", record!.Names);
        Assert.DoesNotContain("SELECT", record.Names);
    }

    [Fact]
    public async Task Progress_is_reported()
    {
        var index = new FileIndexService(fs, store);
        var reports = new List<IndexProgress>();
        index.ProgressChanged += reports.Add;
        await index.StartBuild("dev").Completion;
        Assert.NotEmpty(reports);
        Assert.False(reports[^1].Running);
        Assert.Contains("Indexed", reports[^1].Message);
    }

    [Fact]
    public async Task Building_a_missing_location_does_not_throw()
    {
        var index = new FileIndexService(fs, store);
        var progress = index.StartBuild("nope");
        await progress.Completion;
        Assert.False(progress.Running);
        Assert.Equal(1, progress.Errors);
    }
}
