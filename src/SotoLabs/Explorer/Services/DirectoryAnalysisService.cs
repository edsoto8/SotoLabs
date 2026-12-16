using System.Diagnostics;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public sealed record FolderSize(string Name, string Path, long Bytes, int Files, bool IsFilesHere = false);

public sealed record ExtensionStat(string Extension, int Count, long Bytes);

/// <summary>Files that share a name. Same name does not mean same content: these are not confirmed duplicates.</summary>
public sealed record NameGroup(string Name, int Count, IReadOnlyList<string> Paths);

/// <summary>One on-demand analysis of a folder tree. Lists are refreshed (throttled) while it runs.</summary>
public sealed class AnalysisRun
{
    public const int TopCount = 50;

    public required string RootId { get; init; }
    public required string Path { get; init; }
    public SearchStatus Status { get; set; } = SearchStatus.Running;
    public int Files { get; set; }
    public int Folders { get; set; }
    public long TotalBytes { get; set; }

    /// <summary>Files whose size could not be read (excluded from totals).</summary>
    public int FilesWithoutSize { get; set; }

    public int Errors { get; set; }
    public List<string> ErrorPaths { get; } = [];
    public int Excluded { get; set; }
    public IReadOnlyList<string> Exclusions { get; init; } = [];

    public IReadOnlyList<FileEntry> LargestFiles { get; set; } = [];
    public IReadOnlyList<FolderSize> LargestFolders { get; set; } = [];
    public IReadOnlyList<ExtensionStat> Extensions { get; set; } = [];
    public IReadOnlyList<FileEntry> RecentFiles { get; set; } = [];
    public List<string> EmptyDirectories { get; } = [];
    public IReadOnlyList<NameGroup> SameNameGroups { get; set; } = [];

    public long StartedAt { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? FinishedAt { get; set; }
    public CancellationTokenSource Cancellation { get; } = new();
    public Task Completion { get; set; } = Task.CompletedTask;

    public bool IsRunning => Status == SearchStatus.Running;

    /// <summary>True when every folder was read: totals are exact for what is accessible.</summary>
    public bool IsComplete => Status == SearchStatus.Complete;

    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();

    public string StatusText => Status switch
    {
        SearchStatus.Running => $"Analyzing… {Files:N0} files, {Folders:N0} folders",
        SearchStatus.Complete => "Complete",
        SearchStatus.Partial => "Partial — some folders were skipped or could not be read",
        SearchStatus.Cancelled => "Stopped — results cover only what was read",
        _ => "Failed",
    };
}

/// <summary>
/// Folder statistics computed on demand from a recursive walk (sizes come from per-file metadata,
/// so this can be slow on large trees; it is cancellable and shows partial results as it goes).
/// </summary>
public sealed class DirectoryAnalysisService(IReadOnlyFileSystem fs)
{
    public static readonly TimeSpan NotifyInterval = TimeSpan.FromMilliseconds(200);

    public AnalysisRun Start(string rootId, string path, IReadOnlyCollection<string>? exclusions = null, int concurrency = 6)
    {
        var run = new AnalysisRun { RootId = rootId, Path = path, Exclusions = exclusions?.ToList() ?? [] };
        run.Completion = ExecuteAsync(run, concurrency);
        return run;
    }

    public static void Cancel(AnalysisRun? run)
    {
        if (run is { IsRunning: true }) run.Cancellation.Cancel();
    }

    private sealed class Accumulator
    {
        public readonly PriorityQueue<FileEntry, long> Largest = new();
        public readonly PriorityQueue<FileEntry, long> Recent = new();
        public readonly Dictionary<string, (string Path, long Bytes, int Files)> Folders = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (int Count, long Bytes)> Extensions = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (int Count, List<string> Sample)> Names = new(StringComparer.OrdinalIgnoreCase);
        public long FilesHereBytes;
        public int FilesHere;
    }

    private async Task ExecuteAsync(AnalysisRun run, int concurrency)
    {
        await Task.Yield();
        var acc = new Accumulator();
        var clock = Stopwatch.StartNew();
        long lastNotify = 0;
        var truncated = false;
        try
        {
            var options = new WalkOptions { Exclusions = run.Exclusions, IncludeMetadata = true, Concurrency = concurrency };
            await foreach (var batch in fs.WalkAsync(run.RootId, run.Path, options, run.Cancellation.Token))
            {
                foreach (var e in batch.Entries) Add(run, acc, e);
                run.Errors = batch.ErrorCount;
                run.Excluded = batch.Excluded;
                if (run.ErrorPaths.Count < 50) run.ErrorPaths.AddRange(batch.ErrorPaths.Take(50 - run.ErrorPaths.Count));
                run.EmptyDirectories.AddRange(batch.EmptyDirectories);
                truncated |= batch.Truncated;
                if (clock.ElapsedMilliseconds - lastNotify >= NotifyInterval.TotalMilliseconds)
                {
                    lastNotify = clock.ElapsedMilliseconds;
                    Publish(run, acc);
                    run.NotifyChanged();
                }

                if (run.Cancellation.IsCancellationRequested) break;
            }

            run.Status = run.Cancellation.IsCancellationRequested ? SearchStatus.Cancelled
                : run.Errors > 0 || run.Excluded > 0 || truncated || run.FilesWithoutSize > 0 ? SearchStatus.Partial
                : SearchStatus.Complete;
        }
        catch (OperationCanceledException)
        {
            run.Status = SearchStatus.Cancelled;
        }
        catch (Exception ex) when (ex is Microsoft.JSInterop.JSException or InvalidOperationException)
        {
            run.ErrorPaths.Add(ex.Message);
            run.Status = SearchStatus.Failed;
        }

        Publish(run, acc);
        run.FinishedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        run.NotifyChanged();
    }

    private static void Add(AnalysisRun run, Accumulator acc, FileEntry e)
    {
        // Immediate child of the analyzed folder that contains this entry.
        var relative = run.Path.Length == 0 ? e.Path : e.Path[(run.Path.Length + 1)..];
        var slash = relative.IndexOf('/');
        var top = slash < 0 ? null : relative[..slash];

        if (e.IsDirectory)
        {
            run.Folders++;
            if (top is null) acc.Folders.TryAdd(e.Name, (e.Path, 0, 0));
            return;
        }

        run.Files++;
        if (acc.Names.TryGetValue(e.Name, out var group))
        {
            if (group.Sample.Count < 20) group.Sample.Add(e.Path);
            acc.Names[e.Name] = (group.Count + 1, group.Sample);
        }
        else
        {
            acc.Names[e.Name] = (1, [e.Path]);
        }

        if (e.Size is not { } size)
        {
            run.FilesWithoutSize++;
            return;
        }

        run.TotalBytes += size;
        var ext = e.Extension.Length == 0 ? "(none)" : e.Extension;
        var stat = acc.Extensions.GetValueOrDefault(ext);
        acc.Extensions[ext] = (stat.Count + 1, stat.Bytes + size);

        if (top is null)
        {
            acc.FilesHere++;
            acc.FilesHereBytes += size;
        }
        else
        {
            var folder = acc.Folders.GetValueOrDefault(top, (EntryPath.Combine(run.Path, top), 0, 0));
            acc.Folders[top] = (folder.Path, folder.Bytes + size, folder.Files + 1);
        }

        if (acc.Largest.Count < AnalysisRun.TopCount) acc.Largest.Enqueue(e, size);
        else if (acc.Largest.TryPeek(out _, out var min) && size > min) acc.Largest.EnqueueDequeue(e, size);

        if (e.ModifiedMs is { } modified)
        {
            if (acc.Recent.Count < AnalysisRun.TopCount) acc.Recent.Enqueue(e, modified);
            else if (acc.Recent.TryPeek(out _, out var oldest) && modified > oldest) acc.Recent.EnqueueDequeue(e, modified);
        }
    }

    private static void Publish(AnalysisRun run, Accumulator acc)
    {
        run.LargestFiles = acc.Largest.UnorderedItems.Select(x => x.Element).OrderByDescending(e => e.Size).ThenBy(e => e.Path, StringComparer.Ordinal).ToList();
        run.RecentFiles = acc.Recent.UnorderedItems.Select(x => x.Element).OrderByDescending(e => e.ModifiedMs).ThenBy(e => e.Path, StringComparer.Ordinal).ToList();
        var folders = acc.Folders.Select(kv => new FolderSize(kv.Key, kv.Value.Path, kv.Value.Bytes, kv.Value.Files)).ToList();
        if (acc.FilesHere > 0) folders.Add(new FolderSize("(files in this folder)", run.Path, acc.FilesHereBytes, acc.FilesHere, IsFilesHere: true));
        run.LargestFolders = folders.OrderByDescending(f => f.Bytes).ThenBy(f => f.Name, NaturalComparer.Instance).Take(AnalysisRun.TopCount).ToList();
        run.Extensions = acc.Extensions.Select(kv => new ExtensionStat(kv.Key, kv.Value.Count, kv.Value.Bytes))
            .OrderByDescending(s => s.Bytes).ThenByDescending(s => s.Count).ThenBy(s => s.Extension, StringComparer.Ordinal).ToList();
        run.SameNameGroups = acc.Names.Where(kv => kv.Value.Count > 1)
            .Select(kv => new NameGroup(kv.Key, kv.Value.Count, kv.Value.Sample.ToList()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Name, NaturalComparer.Instance)
            .Take(AnalysisRun.TopCount).ToList();
    }
}
