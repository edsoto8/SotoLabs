using System.Runtime.CompilerServices;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

internal static class SearchFixtures
{
    public const long Day = 24 * 60 * 60 * 1000L;
    public const long BaseTime = 1_765_000_000_000; // Dec 2025

    /// <summary>A small developer workspace with two locations: "dev" and "docs".</summary>
    public static InMemoryFileSystem Workspace()
    {
        var fs = new InMemoryFileSystem();
        fs.AddFile("dev", "Projects/SotoLabs/src/Program.cs", "var app = Build();\n// TODO: settle\nRun(app);\n", BaseTime)
            .AddFile("dev", "Projects/SotoLabs/src/Services/SettlementService.cs", "public class SettlementService\n{\n    // TODO tidy\n}\n", BaseTime + Day)
            .AddFile("dev", "Projects/SotoLabs/src/Services/Payments.cs", "class Payments { }\n", BaseTime + 2 * Day)
            .AddFile("dev", "Projects/SotoLabs/README.md", "# SotoLabs\nBuild. Experiment. Learn.\n", BaseTime + 3 * Day)
            .AddFile("dev", "Projects/SotoLabs/SotoLabs.slnx", "<Solution/>", BaseTime)
            .AddFile("dev", "Projects/Other/readme-old.txt", "old notes", BaseTime)
            .AddFile("dev", "Projects/Other/docs/readme/guide.txt", "guide", BaseTime)
            .AddFile("dev", "Scripts/settlement_report.sql", "SELECT * FROM Settlement WHERE id = 1;\nselect 2;\n", BaseTime + 4 * Day)
            .AddFile("dev", "Scripts/cleanup.sql", "DELETE FROM temp;", BaseTime)
            .AddFile("dev", "web/node_modules/left-pad/index.js", "module.exports = x;", BaseTime)
            .AddFile("dev", "web/app.js", "console.log('settlement');", BaseTime)
            .AddDirectory("dev", "empty-folder")
            .AddFile("docs", "Invoices/invoice-2024.pdf", "", BaseTime, size: 3 * 1024 * 1024)
            .AddFile("docs", "Invoices/invoice-2023.pdf", "", BaseTime - 400 * Day, size: 2 * 1024 * 1024)
            .AddFile("docs", "Photos/beach.jpg", "", BaseTime, size: 12 * 1024 * 1024)
            .AddFile("docs", "notes.txt", "settlement meeting notes", BaseTime);
        return fs;
    }

    public static MountedLocation Root(string id, MountStatus status = MountStatus.Connected) =>
        new() { Id = id, Name = id, Status = status };

    public static async Task<SearchRun> RunAsync(FileSearchService service, SearchRequest request)
    {
        var run = service.Start(request);
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(20));
        return run;
    }
}

/// <summary>Delegates to an inner file system but holds walks until <see cref="Release"/> is called.</summary>
internal sealed class GatedFileSystem(IReadOnlyFileSystem inner) : IReadOnlyFileSystem
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => gate.TrySetResult();

    public async Task<DirectoryListing> ListAsync(string rootId, string path, CancellationToken cancellationToken = default)
    {
        await gate.Task.WaitAsync(cancellationToken);
        return await inner.ListAsync(rootId, path, cancellationToken);
    }

    public Task<bool> LoadMetadataAsync(DirectoryListing listing, int start, int count, CancellationToken cancellationToken = default) =>
        inner.LoadMetadataAsync(listing, start, count, cancellationToken);

    public Task<FileEntry?> StatAsync(string rootId, string path, CancellationToken cancellationToken = default) =>
        inner.StatAsync(rootId, path, cancellationToken);

    public async IAsyncEnumerable<WalkBatch> WalkAsync(string rootId, string path, WalkOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await gate.Task.WaitAsync(cancellationToken);
        await foreach (var b in inner.WalkAsync(rootId, path, options, cancellationToken)) yield return b;
    }

    public Task<TextReadResult> ReadTextAsync(string rootId, string path, long maxBytes, CancellationToken cancellationToken = default) =>
        inner.ReadTextAsync(rootId, path, maxBytes, cancellationToken);

    public Task<IReadOnlyList<TextReadResult>> ReadTextBatchAsync(string rootId, IReadOnlyList<string> paths, long maxBytes,
        CancellationToken cancellationToken = default) => inner.ReadTextBatchAsync(rootId, paths, maxBytes, cancellationToken);

    public Task<ObjectUrlResult> CreateObjectUrlAsync(string rootId, string path, string owner) => inner.CreateObjectUrlAsync(rootId, path, owner);

    public Task ReleaseObjectUrlsAsync(string owner) => inner.ReleaseObjectUrlsAsync(owner);

    public Task<bool> DownloadAsync(string rootId, string path) => inner.DownloadAsync(rootId, path);
}
