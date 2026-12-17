using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class InMemoryFileSystemTests
{
    private readonly InMemoryFileSystem fs = Workspace();

    private async Task<List<WalkBatch>> Walk(string root, string path, WalkOptions? options = null)
    {
        var batches = new List<WalkBatch>();
        await foreach (var b in fs.WalkAsync(root, path, options ?? new WalkOptions())) batches.Add(b);
        return batches;
    }

    [Fact]
    public async Task List_returns_names_and_kinds_without_metadata()
    {
        var listing = await fs.ListAsync("dev", "Projects/SotoLabs");
        Assert.True(listing.Ok);
        Assert.Equal("dev", listing.RootId);
        Assert.Equal("Projects/SotoLabs", listing.Path);
        Assert.NotNull(listing.Token);
        Assert.Equal(["src", "README.md", ".gitignore", "docs"], listing.Entries.Select(e => e.Name));
        Assert.Equal([true, false, false, true], listing.Entries.Select(e => e.IsDirectory));
        Assert.All(listing.Entries, e => Assert.Null(e.Size));
        Assert.Equal(1, fs.ListCalls);
        Assert.NotEqual(listing.Token, (await fs.ListAsync("dev", "Projects/SotoLabs")).Token);
    }

    [Theory]
    [InlineData("nope", "", FsErrorKind.Unavailable)]
    [InlineData("dev", "missing", FsErrorKind.NotFound)]
    [InlineData("dev", "top.txt", FsErrorKind.NotADirectory)]
    [InlineData("dev", "Denied", FsErrorKind.PermissionDenied)]
    [InlineData("dev", "..", FsErrorKind.NotFound)]
    [InlineData("dev", "Projects/..", FsErrorKind.NotFound)]
    [InlineData("dev", "Projects/../Projects", FsErrorKind.NotFound)]
    [InlineData("dev", "/Projects", FsErrorKind.NotFound)]
    [InlineData("dev", "Projects/", FsErrorKind.NotFound)]
    [InlineData("dev", "Projects\\SotoLabs", FsErrorKind.NotFound)]
    [InlineData("docs", "../dev", FsErrorKind.NotFound)]
    public async Task List_failures_have_a_kind(string root, string path, FsErrorKind kind)
    {
        var listing = await fs.ListAsync(root, path);
        Assert.False(listing.Ok);
        Assert.Equal(kind, listing.Error);
        Assert.Empty(listing.Entries);
    }

    [Fact]
    public async Task Metadata_is_loaded_on_request_and_errors_are_flagged()
    {
        var listing = await fs.ListAsync("dev", "Projects/SotoLabs/src");
        fs.Remove("dev", "Projects/SotoLabs/src/App.razor");
        Assert.True(await fs.LoadMetadataAsync(listing, 0, 1));
        Assert.False(listing.MetadataComplete);
        Assert.True(await fs.LoadMetadataAsync(listing, 1, 10));
        Assert.True(listing.MetadataComplete);
        Assert.Equal(100, listing.Entries.Single(e => e.Name == "Program.cs").Size);
        Assert.True(listing.Entries.Single(e => e.Name == "App.razor").MetadataError);
    }

    [Fact]
    public async Task Stat_reports_files_folders_and_roots()
    {
        var file = (await fs.StatAsync("dev", "Projects/SotoLabs/README.md"))!;
        Assert.False(file.IsDirectory);
        Assert.Equal(300, file.Size);
        Assert.Equal("Projects/SotoLabs", file.ParentPath);
        var root = (await fs.StatAsync("dev", ""))!;
        Assert.True(root.IsDirectory);
        Assert.Equal("dev", root.Name);
        Assert.Null(await fs.StatAsync("dev", "missing"));
        Assert.Null(await fs.StatAsync("dev", "Projects/SotoLabs/../SotoLabs/README.md"));
        Assert.Null(await fs.StatAsync("nope", ""));
    }

    [Fact]
    public async Task Walk_enumerates_everything_breadth_first()
    {
        var batches = await Walk("dev", "Projects");
        var done = Assert.Single(batches);
        Assert.True(done.Done);
        Assert.False(done.Truncated);
        Assert.Equal(
            ["SotoLabs", "Other", "src", "README.md", ".gitignore", "docs", "notes.txt", "Program.cs", "App.razor"],
            done.Entries.Select(e => e.Name));
        Assert.Equal(5, done.DirectoriesVisited);
        Assert.Equal(["Projects/SotoLabs/docs"], done.EmptyDirectories);
        Assert.Equal(300, done.Entries.Single(e => e.Name == "README.md").Size);
    }

    [Fact]
    public async Task Walk_honours_exclusions_metadata_and_limits()
    {
        var excluded = (await Walk("dev", "", new WalkOptions { Exclusions = ["projects"], IncludeMetadata = false })).Single();
        Assert.Equal(1, excluded.Excluded);
        Assert.Contains(excluded.Entries, e => e.Name == "Projects");
        Assert.DoesNotContain(excluded.Entries, e => e.Name == "SotoLabs");
        Assert.All(excluded.Entries, e => Assert.Null(e.Size));

        var limited = (await Walk("dev", "", new WalkOptions { MaxEntries = 2 })).Single();
        Assert.True(limited.Truncated);
        Assert.Equal(2, limited.Entries.Count);
    }

    [Fact]
    public async Task Walk_reports_unreadable_folders_and_batches()
    {
        var batches = await Walk("dev", "", new WalkOptions { BatchSize = 2 });
        Assert.True(batches.Count > 1);
        Assert.True(batches[^1].Done);
        Assert.All(batches.SkipLast(1), b => Assert.False(b.Done));
        Assert.Equal(["Denied"], batches.SelectMany(b => b.ErrorPaths));
        // Counts are running totals (like fs.js): the last batch has the final numbers.
        Assert.Equal(1, batches[^1].ErrorCount);
        Assert.Equal(6, batches[^1].DirectoriesVisited); // the denied folder is not counted
        Assert.Equal(12, batches.Sum(b => b.Entries.Count));

        var missing = Assert.Single(await Walk("dev", "nope"));
        Assert.True(missing.Done);
        Assert.Equal(1, missing.ErrorCount);
    }

    [Fact]
    public async Task Walk_can_be_cancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in fs.WalkAsync("dev", "", new WalkOptions(), cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task ReadText_decodes_truncates_and_detects_binary()
    {
        var text = await fs.ReadTextAsync("dev", "Projects/SotoLabs/README.md", 1000);
        Assert.True(text.Ok);
        Assert.Equal("# SotoLabs", text.Text);
        Assert.False(text.Truncated);

        var cut = await fs.ReadTextAsync("dev", "Projects/SotoLabs/README.md", 3);
        Assert.Equal("# S", cut.Text);
        Assert.True(cut.Truncated);

        fs.AddBinary("dev", "bin.dat", [1, 0, 2]);
        var binary = await fs.ReadTextAsync("dev", "bin.dat", 1000);
        Assert.True(binary.Binary);
        Assert.Equal("", binary.Text);

        Assert.Equal(FsErrorKind.NotFound, (await fs.ReadTextAsync("dev", "Projects", 10)).Error);
        Assert.False((await fs.ReadTextAsync("dev", "../dev/top.txt", 10)).Ok);
        var batch = await fs.ReadTextBatchAsync("dev", ["top.txt", "missing", "Projects/Other/notes.txt"], 100);
        Assert.Equal(["top", "", "notes"], batch.Select(r => r.Text));
        Assert.Equal([true, false, true], batch.Select(r => r.Ok));
    }

    [Fact]
    public async Task Object_urls_and_downloads_are_recorded_and_never_change_files()
    {
        var url = await fs.CreateObjectUrlAsync("dev", "top.txt", "owner");
        Assert.True(url.Ok);
        Assert.StartsWith("blob:", url.Url);
        Assert.False((await fs.CreateObjectUrlAsync("dev", "Projects", "owner")).Ok);
        await fs.ReleaseObjectUrlsAsync("owner");
        Assert.Equal(["owner"], fs.ReleasedOwners);

        Assert.True(await fs.DownloadAsync("dev", "top.txt"));
        Assert.False(await fs.DownloadAsync("dev", "Projects"));
        Assert.Equal(["dev:top.txt", "dev:Projects"], fs.Downloads);
        Assert.Equal("top", (await fs.ReadTextAsync("dev", "top.txt", 100)).Text);
    }

    [Fact]
    public async Task Fixture_helpers_replace_and_remove()
    {
        fs.AddFile("dev", "top.txt", "changed");
        Assert.Equal("changed", (await fs.ReadTextAsync("dev", "top.txt", 100)).Text);
        fs.Remove("dev", "top.txt");
        Assert.Null(await fs.StatAsync("dev", "top.txt"));
        fs.RemoveRoot("docs");
        Assert.Equal(FsErrorKind.Unavailable, (await fs.ListAsync("docs", "")).Error);
    }

    [Fact]
    public async Task Malicious_names_are_listed_verbatim()
    {
        var evil = new InMemoryFileSystem();
        foreach (var name in MaliciousNames) evil.AddFile("r", name, name);
        var listing = await evil.ListAsync("r", "");
        Assert.Equal(MaliciousNames.Order(StringComparer.Ordinal), listing.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        foreach (var name in MaliciousNames) Assert.Equal(name, (await evil.ReadTextAsync("r", name, 10_000)).Text);
    }
}
