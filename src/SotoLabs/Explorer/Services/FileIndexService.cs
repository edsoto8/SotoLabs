using Microsoft.JSInterop;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// One location's metadata index as stored in the browser: packed exactly like walk batches
/// (paths joined by '\0', kinds as 'd'/'f', sizes/dates as Float64 pairs). File contents are
/// never part of it.
/// </summary>
public sealed class IndexRecord
{
    public const int CurrentFormat = 1;

    public string RootId { get; set; } = "";
    public int Format { get; set; } = CurrentFormat;
    public long BuiltAt { get; set; }
    public int Count { get; set; }
    public bool Complete { get; set; }
    public int Errors { get; set; }
    public int Excluded { get; set; }
    public string[] Exclusions { get; set; } = [];
    public string Names { get; set; } = "";
    public string Kinds { get; set; } = "";
    public byte[] Meta { get; set; } = [];
}

/// <summary>Summary of a stored index without its data.</summary>
public sealed record IndexSummary(string RootId, long BuiltAt, int Count, bool Complete, int Errors);

/// <summary>Where indexes are persisted. The browser implementation uses IndexedDB (db.js).</summary>
public interface IIndexStore
{
    Task<bool> SaveAsync(IndexRecord record);
    Task<IndexRecord?> LoadAsync(string rootId);
    Task<bool> DeleteAsync(string rootId);
    Task<IReadOnlyList<IndexSummary>> ListAsync();
}

/// <summary>IndexedDB-backed store over <c>js/explorer/db.js</c>.</summary>
public sealed class JsIndexStore(IJSRuntime js) : IIndexStore, IAsyncDisposable
{
    private IJSObjectReference? module;

    private async Task<IJSObjectReference> ModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/explorer/db.js");

    public async Task<bool> SaveAsync(IndexRecord record) => await (await ModuleAsync()).InvokeAsync<bool>("indexPut", record);

    public async Task<IndexRecord?> LoadAsync(string rootId) => await (await ModuleAsync()).InvokeAsync<IndexRecord?>("indexGet", rootId);

    public async Task<bool> DeleteAsync(string rootId) => await (await ModuleAsync()).InvokeAsync<bool>("indexDelete", rootId);

    public async Task<IReadOnlyList<IndexSummary>> ListAsync() =>
        await (await ModuleAsync()).InvokeAsync<IndexSummary[]>("indexList");

    public async ValueTask DisposeAsync()
    {
        if (module is null) return;
        try
        {
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }

        module = null;
    }
}

/// <summary>Volatile store for tests and benchmarks.</summary>
public sealed class InMemoryIndexStore : IIndexStore
{
    private readonly Dictionary<string, IndexRecord> records = new(StringComparer.Ordinal);

    public int Saves { get; private set; }

    public Task<bool> SaveAsync(IndexRecord record)
    {
        Saves++;
        records[record.RootId] = record;
        return Task.FromResult(true);
    }

    public Task<IndexRecord?> LoadAsync(string rootId) => Task.FromResult(records.GetValueOrDefault(rootId));

    public Task<bool> DeleteAsync(string rootId) => Task.FromResult(records.Remove(rootId));

    public Task<IReadOnlyList<IndexSummary>> ListAsync() =>
        Task.FromResult<IReadOnlyList<IndexSummary>>(records.Values
            .Select(r => new IndexSummary(r.RootId, r.BuiltAt, r.Count, r.Complete, r.Errors)).ToList());
}

public enum IndexState
{
    NotIndexed,
    Building,
    Ready,

    /// <summary>Usable, but probably out of date (old, or the top-level folder changed).</summary>
    Stale,
    Failed,
}

public sealed record IndexStatus(IndexState State, long? BuiltAt, int Count, bool Complete, int Errors, string? Message = null)
{
    public bool Usable => State is IndexState.Ready or IndexState.Stale || (State == IndexState.Building && BuiltAt is not null);
}

public sealed class IndexBuildOptions
{
    public IReadOnlyCollection<string> Exclusions { get; init; } = ExplorerSettings.DefaultExclusions;
    public int BatchSize { get; init; } = 2000;
    public int Concurrency { get; init; } = 6;
}

/// <summary>Progress of one index build. Changes are reported through <see cref="FileIndexService.ProgressChanged"/>.</summary>
public sealed class IndexProgress
{
    public required string RootId { get; init; }
    public int Entries { get; set; }
    public int Directories { get; set; }
    public int Errors { get; set; }
    public int Excluded { get; set; }
    public bool Running { get; set; } = true;
    public bool Cancelled { get; set; }
    public bool Failed { get; set; }
    public string? Message { get; set; }
    public long StartedAt { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? FinishedAt { get; set; }
    public CancellationTokenSource Cancellation { get; } = new();
    public Task Completion { get; internal set; } = Task.CompletedTask;
}

/// <summary>
/// An index loaded in memory. Entries keep pre-lowered names; lower-case paths are built on first
/// use (most queries are decided by the name alone). Parent paths are shared between siblings.
/// </summary>
public sealed class IndexedLocation
{
    private readonly string[] nameLower;
    private readonly string?[] pathLower;

    public IndexedLocation(string rootId, IReadOnlyList<FileEntry> entries, long builtAt, bool complete, int errors, int excluded,
        IReadOnlyCollection<string> exclusions)
    {
        RootId = rootId;
        Entries = entries;
        BuiltAt = builtAt;
        Complete = complete;
        Errors = errors;
        Excluded = excluded;
        Exclusions = exclusions.ToArray();
        nameLower = new string[entries.Count];
        pathLower = new string?[entries.Count];
        for (var i = 0; i < entries.Count; i++) nameLower[i] = entries[i].Name.ToLowerInvariant();
    }

    public string RootId { get; }
    public IReadOnlyList<FileEntry> Entries { get; }
    public long BuiltAt { get; }
    public bool Complete { get; }
    public int Errors { get; }
    public int Excluded { get; }
    public string[] Exclusions { get; }
    public int Count => Entries.Count;

    public string NameLower(int i) => nameLower[i];

    public string PathLower(int i) => pathLower[i] ??= Entries[i].Path.ToLowerInvariant();

    /// <summary>True when a path lies inside a folder the index skipped (e.g. node_modules).</summary>
    public bool ExcludesPath(string path)
    {
        if (Exclusions.Length == 0 || path.Length == 0) return false;
        foreach (var segment in EntryPath.Segments(path))
        {
            foreach (var ex in Exclusions)
            {
                if (string.Equals(segment, ex, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Optional metadata index of mounted locations, built on demand from a recursive walk and
/// persisted in IndexedDB so repeated searches do not re-read the disk. Only metadata the
/// browser exposes is stored (path, kind, size, last modified). Indexes are snapshots: the
/// browser offers no change notifications, so they go stale and are refreshed manually.
/// </summary>
public sealed class FileIndexService(IReadOnlyFileSystem fs, IIndexStore store)
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private readonly Dictionary<string, IndexSummary> summaries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IndexedLocation> loaded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IndexProgress> builds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> failures = new(StringComparer.Ordinal);
    private readonly HashSet<string> staleFlags = new(StringComparer.Ordinal);
    private bool initialized;

    /// <summary>Clock for staleness (tests override).</summary>
    public Func<long> Now { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>Incremented whenever any index is added, replaced or removed (cache invalidation).</summary>
    public int Version { get; private set; }

    /// <summary>Raised with a root id when its index status changes.</summary>
    public event Action<string>? Changed;

    /// <summary>Raised (throttled) while an index builds.</summary>
    public event Action<IndexProgress>? ProgressChanged;

    public IReadOnlyCollection<string> IndexedRoots => summaries.Keys;

    /// <summary>Reads the list of stored indexes (not their data).</summary>
    public async Task InitializeAsync()
    {
        if (initialized) return;
        initialized = true;
        try
        {
            foreach (var s in await store.ListAsync()) summaries[s.RootId] = s;
        }
        catch (JSException)
        {
            // Storage unavailable: indexes simply aren't persisted.
        }
    }

    public IndexStatus Status(string rootId)
    {
        summaries.TryGetValue(rootId, out var summary);
        if (builds.TryGetValue(rootId, out var progress) && progress.Running)
        {
            return new IndexStatus(IndexState.Building, summary?.BuiltAt, summary?.Count ?? 0, summary?.Complete ?? false, summary?.Errors ?? 0,
                $"Indexing… {progress.Entries:N0} entries");
        }

        if (failures.TryGetValue(rootId, out var failure) && summary is null) return new IndexStatus(IndexState.Failed, null, 0, false, 0, failure);
        if (summary is null) return new IndexStatus(IndexState.NotIndexed, null, 0, false, 0);
        var stale = staleFlags.Contains(rootId) || Now() - summary.BuiltAt > StaleAfter.TotalMilliseconds;
        return new IndexStatus(stale ? IndexState.Stale : IndexState.Ready, summary.BuiltAt, summary.Count, summary.Complete, summary.Errors,
            stale ? "The index may be out of date — rebuild it to pick up changes." : null);
    }

    public bool HasIndex(string rootId) => summaries.ContainsKey(rootId);

    public IndexProgress? Progress(string rootId) => builds.GetValueOrDefault(rootId);

    public bool IsBuilding(string rootId) => builds.TryGetValue(rootId, out var p) && p.Running;

    /// <summary>The in-memory index if it has been loaded.</summary>
    public IndexedLocation? GetEntries(string rootId) => loaded.GetValueOrDefault(rootId);

    /// <summary>Loads an index into memory (from storage on first use). Null when there is none.</summary>
    public async Task<IndexedLocation?> LoadAsync(string rootId)
    {
        if (loaded.TryGetValue(rootId, out var index)) return index;
        if (!summaries.ContainsKey(rootId)) return null;
        IndexRecord? record;
        try
        {
            record = await store.LoadAsync(rootId);
        }
        catch (JSException)
        {
            return null;
        }

        if (record is null || record.Format != IndexRecord.CurrentFormat)
        {
            summaries.Remove(rootId);
            return null;
        }

        index = Unpack(record);
        loaded[rootId] = index;
        return index;
    }

    /// <summary>Starts (or restarts) building the index of a location. The returned progress tracks it.</summary>
    public IndexProgress StartBuild(string rootId, IndexBuildOptions? options = null)
    {
        options ??= new IndexBuildOptions();
        if (builds.TryGetValue(rootId, out var existing) && existing.Running) existing.Cancellation.Cancel();
        var progress = new IndexProgress { RootId = rootId };
        builds[rootId] = progress;
        failures.Remove(rootId);
        progress.Completion = BuildAsync(rootId, options, progress);
        Changed?.Invoke(rootId);
        return progress;
    }

    public void CancelBuild(string rootId)
    {
        if (builds.TryGetValue(rootId, out var p) && p.Running) p.Cancellation.Cancel();
    }

    private async Task BuildAsync(string rootId, IndexBuildOptions options, IndexProgress progress)
    {
        // Let the caller see the progress object before the first await on the file system.
        await Task.Yield();
        var token = progress.Cancellation.Token;
        var entries = new List<FileEntry>();
        var lastReport = 0L;
        var truncated = false;
        try
        {
            var walk = new WalkOptions
            {
                Exclusions = options.Exclusions,
                IncludeMetadata = true,
                BatchSize = options.BatchSize,
                Concurrency = options.Concurrency,
            };
            await foreach (var batch in fs.WalkAsync(rootId, "", walk, token))
            {
                entries.AddRange(batch.Entries);
                progress.Entries = entries.Count;
                progress.Directories = batch.DirectoriesVisited;
                progress.Errors = batch.ErrorCount;
                progress.Excluded = batch.Excluded;
                truncated |= batch.Truncated;
                var now = Environment.TickCount64;
                if (now - lastReport > 150)
                {
                    lastReport = now;
                    ProgressChanged?.Invoke(progress);
                }

                if (token.IsCancellationRequested) break;
            }

            if (token.IsCancellationRequested)
            {
                progress.Cancelled = true;
                progress.Message = "Indexing stopped. The previous index (if any) is kept.";
                return;
            }

            var index = new IndexedLocation(rootId, entries, Now(), complete: progress.Errors == 0 && !truncated, progress.Errors,
                progress.Excluded, options.Exclusions);
            loaded[rootId] = index;
            staleFlags.Remove(rootId);
            summaries[rootId] = new IndexSummary(rootId, index.BuiltAt, index.Count, index.Complete, index.Errors);
            Version++;
            bool saved;
            try
            {
                saved = await store.SaveAsync(Pack(index));
            }
            catch (JSException)
            {
                saved = false;
            }

            progress.Message = saved
                ? $"Indexed {index.Count:N0} entries."
                : $"Indexed {index.Count:N0} entries (kept for this session only: browser storage is unavailable).";
        }
        catch (OperationCanceledException)
        {
            progress.Cancelled = true;
            progress.Message = "Indexing stopped. The previous index (if any) is kept.";
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException)
        {
            progress.Failed = true;
            progress.Message = $"Indexing failed: {ex.Message}";
            failures[rootId] = progress.Message;
        }
        finally
        {
            progress.Running = false;
            progress.FinishedAt = Now();
            ProgressChanged?.Invoke(progress);
            Changed?.Invoke(rootId);
        }
    }

    /// <summary>
    /// Cheap staleness check: compares the location's top-level entries with the index's. Any
    /// difference marks the index stale. Deeper changes are not detected (that would need a full walk).
    /// </summary>
    public async Task<bool> CheckStaleAsync(string rootId)
    {
        var index = await LoadAsync(rootId);
        if (index is null) return false;
        var listing = await fs.ListAsync(rootId, "");
        if (!listing.Ok) return false;
        var indexed = index.Entries.Where(e => e.ParentPath.Length == 0).Select(e => (e.Name, e.IsDirectory)).ToHashSet();
        var current = listing.Entries.Select(e => (e.Name, e.IsDirectory)).ToHashSet();
        var stale = !indexed.SetEquals(current);
        if (stale && staleFlags.Add(rootId)) Changed?.Invoke(rootId);
        return stale;
    }

    public async Task RemoveAsync(string rootId)
    {
        CancelBuild(rootId);
        loaded.Remove(rootId);
        summaries.Remove(rootId);
        staleFlags.Remove(rootId);
        failures.Remove(rootId);
        builds.Remove(rootId);
        Version++;
        try
        {
            await store.DeleteAsync(rootId);
        }
        catch (JSException)
        {
        }

        Changed?.Invoke(rootId);
    }

    public async Task ClearAllAsync()
    {
        foreach (var rootId in summaries.Keys.Concat(loaded.Keys).Concat(builds.Keys).Distinct().ToList()) await RemoveAsync(rootId);
        try
        {
            foreach (var s in await store.ListAsync()) await store.DeleteAsync(s.RootId);
        }
        catch (JSException)
        {
        }
    }

    // ---- packing -----------------------------------------------------------------------------

    public static IndexRecord Pack(IndexedLocation index)
    {
        var count = index.Count;
        var names = new string[count];
        var kinds = new char[count];
        var meta = new double[count * 2];
        for (var i = 0; i < count; i++)
        {
            var e = index.Entries[i];
            names[i] = e.Path;
            kinds[i] = e.IsDirectory ? 'd' : 'f';
            meta[i * 2] = e.MetadataError ? -1 : e.Size is { } s ? s : double.NaN;
            meta[i * 2 + 1] = e.ModifiedMs is { } m ? m : double.NaN;
        }

        var bytes = new byte[meta.Length * 8];
        Buffer.BlockCopy(meta, 0, bytes, 0, bytes.Length);
        return new IndexRecord
        {
            RootId = index.RootId,
            BuiltAt = index.BuiltAt,
            Count = count,
            Complete = index.Complete,
            Errors = index.Errors,
            Excluded = index.Excluded,
            Exclusions = index.Exclusions,
            Names = string.Join('\0', names),
            Kinds = new string(kinds),
            Meta = bytes,
        };
    }

    /// <summary>
    /// Decodes a stored index. Sibling entries share one parent-path string (looked up by span, so
    /// no temporary substrings), which keeps a 100k-entry index compact.
    /// </summary>
    public static IndexedLocation Unpack(IndexRecord record)
    {
        var names = record.Names ?? "";
        var kinds = record.Kinds ?? "";
        var values = PackedEntries.Doubles(record.Meta);
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        var lookup = parents.GetAlternateLookup<ReadOnlySpan<char>>();
        var entries = new List<FileEntry>(Math.Max(0, record.Count));
        var span = names.AsSpan();
        var i = 0;
        var pos = 0;
        while (pos <= span.Length && i < kinds.Length && names.Length > 0)
        {
            var end = span[pos..].IndexOf('\0');
            var path = end < 0 ? span[pos..] : span.Slice(pos, end);
            var slash = path.LastIndexOf('/');
            var parentSpan = slash < 0 ? ReadOnlySpan<char>.Empty : path[..slash];
            if (!lookup.TryGetValue(parentSpan, out var parent))
            {
                parent = parentSpan.ToString();
                parents[parent] = parent;
            }

            var name = (slash < 0 ? path : path[(slash + 1)..]).ToString();
            if (EntryPath.IsValidName(name))
            {
                var entry = new FileEntry(record.RootId, parent, name, kinds[i] == 'd');
                if (!entry.IsDirectory && values.Length >= (i + 1) * 2) PackedEntries.Apply(entry, values[i * 2], values[i * 2 + 1]);
                entries.Add(entry);
            }

            i++;
            if (end < 0) break;
            pos += end + 1;
        }

        return new IndexedLocation(record.RootId, entries, record.BuiltAt, record.Complete, record.Errors, record.Excluded, record.Exclusions ?? []);
    }

    /// <summary>Adds an already-built index (benchmarks and tests).</summary>
    public void Import(IndexedLocation index)
    {
        loaded[index.RootId] = index;
        summaries[index.RootId] = new IndexSummary(index.RootId, index.BuiltAt, index.Count, index.Complete, index.Errors);
        Version++;
        Changed?.Invoke(index.RootId);
    }
}
