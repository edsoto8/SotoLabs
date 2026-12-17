using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

public class DirectoryAnalysisTests
{
    private static InMemoryFileSystem Tree()
    {
        var fs = new InMemoryFileSystem();
        fs.AddFile("r", "big/movie.mp4", "", 300, size: 5000)
            .AddFile("r", "big/clip.mp4", "", 200, size: 1000)
            .AddFile("r", "src/a/index.js", "", 100, size: 40)
            .AddFile("r", "src/b/index.js", "", 400, size: 60)
            .AddFile("r", "src/c/INDEX.JS", "", 50, size: 10)
            .AddFile("r", "readme.md", "", 500, size: 7)
            .AddDirectory("r", "empty")
            .AddFile("r", "node_modules/pkg/lib.js", "", 1, size: 99999);
        return fs;
    }

    private static async Task<AnalysisRun> Analyze(InMemoryFileSystem fs, string path = "", IReadOnlyCollection<string>? exclusions = null)
    {
        var run = new DirectoryAnalysisService(fs).Start("r", path, exclusions);
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        return run;
    }

    [Fact]
    public async Task Computes_totals_and_rankings()
    {
        var run = await Analyze(Tree(), exclusions: ["node_modules"]);
        Assert.Equal(6, run.Files);
        Assert.Equal(5000 + 1000 + 40 + 60 + 10 + 7, run.TotalBytes);
        Assert.Equal(["movie.mp4", "clip.mp4", "index.js", "index.js", "INDEX.JS", "readme.md"], run.LargestFiles.Select(e => e.Name));
        Assert.Equal("src/b/index.js", run.LargestFiles[2].Path);
        Assert.Equal("readme.md", run.RecentFiles[0].Name);
        Assert.Equal(["big", "src", "(files in this folder)", "empty", "node_modules"], run.LargestFolders.Select(f => f.Name));
        var src = run.LargestFolders.Single(f => f.Name == "src");
        Assert.Equal(110, src.Bytes);
        Assert.Equal(3, src.Files);
        Assert.True(run.LargestFolders.Single(f => f.Name == "(files in this folder)").IsFilesHere);
        Assert.Equal(new ExtensionStat("mp4", 2, 6000), run.Extensions[0]);
        Assert.Contains(new ExtensionStat("js", 3, 110), run.Extensions);
        Assert.Contains("empty", run.EmptyDirectories);
    }

    [Fact]
    public async Task Same_name_groups_are_case_insensitive_and_not_called_duplicates()
    {
        var run = await Analyze(Tree(), exclusions: ["node_modules"]);
        var group = Assert.Single(run.SameNameGroups);
        Assert.Equal(3, group.Count);
        Assert.Equal(3, group.Paths.Count);
    }

    [Fact]
    public async Task Exclusions_mark_the_analysis_partial()
    {
        var run = await Analyze(Tree(), exclusions: ["node_modules"]);
        Assert.Equal(1, run.Excluded);
        Assert.Equal(SearchStatus.Partial, run.Status);
        Assert.False(run.IsComplete);
        var full = await Analyze(Tree());
        Assert.Equal(SearchStatus.Complete, full.Status);
        Assert.Equal(7, full.Files);
    }

    [Fact]
    public async Task Unreadable_folders_are_counted()
    {
        var fs = Tree();
        fs.Deny("r", "src/b");
        var run = await Analyze(fs);
        Assert.Equal(1, run.Errors);
        Assert.Contains("src/b", run.ErrorPaths);
        Assert.Equal(SearchStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Analyzes_a_subfolder()
    {
        var run = await Analyze(Tree(), "src");
        Assert.Equal(3, run.Files);
        Assert.Equal(["b", "a", "c"], run.LargestFolders.Select(f => f.Name));
        Assert.Equal("src/b", run.LargestFolders[0].Path);
    }

    [Fact]
    public async Task Cancel_stops_with_cancelled_status()
    {
        var gated = new GatedFileSystem(Tree());
        var run = new DirectoryAnalysisService(gated).Start("r", "");
        DirectoryAnalysisService.Cancel(run);
        gated.Release();
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SearchStatus.Cancelled, run.Status);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task Files_without_size_are_reported()
    {
        var fs = new InMemoryFileSystem();
        fs.AddFile("r", "a.txt", "x");
        var service = new DirectoryAnalysisService(new NoMetadataFileSystem(fs));
        var run = service.Start("r", "");
        await run.Completion;
        Assert.Equal(1, run.FilesWithoutSize);
        Assert.Equal(SearchStatus.Partial, run.Status);
    }

    /// <summary>Strips sizes from walk results.</summary>
    private sealed class NoMetadataFileSystem(InMemoryFileSystem inner) : IReadOnlyFileSystem
    {
        public Task<DirectoryListing> ListAsync(string rootId, string path, CancellationToken cancellationToken = default) => inner.ListAsync(rootId, path, cancellationToken);
        public Task<bool> LoadMetadataAsync(DirectoryListing listing, int start, int count, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<FileEntry?> StatAsync(string rootId, string path, CancellationToken cancellationToken = default) => inner.StatAsync(rootId, path, cancellationToken);

        public async IAsyncEnumerable<WalkBatch> WalkAsync(string rootId, string path, WalkOptions options,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var b in inner.WalkAsync(rootId, path, new WalkOptions { IncludeMetadata = false }, cancellationToken)) yield return b;
        }

        public Task<TextReadResult> ReadTextAsync(string rootId, string path, long maxBytes, CancellationToken cancellationToken = default) => inner.ReadTextAsync(rootId, path, maxBytes, cancellationToken);
        public Task<IReadOnlyList<TextReadResult>> ReadTextBatchAsync(string rootId, IReadOnlyList<string> paths, long maxBytes, CancellationToken cancellationToken = default) => inner.ReadTextBatchAsync(rootId, paths, maxBytes, cancellationToken);
        public Task<ObjectUrlResult> CreateObjectUrlAsync(string rootId, string path, string owner) => inner.CreateObjectUrlAsync(rootId, path, owner);
        public Task ReleaseObjectUrlsAsync(string owner) => inner.ReleaseObjectUrlsAsync(owner);
        public Task<bool> DownloadAsync(string rootId, string path) => inner.DownloadAsync(rootId, path);
    }
}
