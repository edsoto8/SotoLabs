namespace SotoLabs.Explorer.Models;

public enum SearchStatus
{
    Running,

    /// <summary>Every location in scope was searched completely.</summary>
    Complete,

    /// <summary>Finished, but some folders could not be read, were excluded, or a limit was hit.</summary>
    Partial,

    /// <summary>The user stopped the search; results so far are shown.</summary>
    Cancelled,

    Failed,
}

/// <summary>How one mounted location was covered by a search (shown so results never over-claim).</summary>
public sealed class SearchCoverage
{
    public required string RootId { get; init; }
    public required string RootName { get; init; }

    /// <summary>"index", "live", "listing" (current folder only) or "skipped".</summary>
    public string Method { get; set; } = "live";

    public string? Note { get; set; }
    public int Scanned { get; set; }
    public int Errors { get; set; }
    public int Excluded { get; set; }
    public long? IndexBuiltAt { get; set; }
    public bool Complete { get; set; }
}

/// <summary>A content-search hit inside a file.</summary>
public sealed record ContentMatch(int Line, string Snippet, int MatchStart, int MatchLength);

/// <summary>
/// One search execution: results arrive incrementally while <see cref="Status"/> is Running.
/// The UI subscribes to <see cref="Changed"/> (raised at most every ~100 ms during a search).
/// </summary>
public sealed class SearchRun
{
    public required string Query { get; init; }
    public SearchScope Scope { get; init; }
    public string BaseRootId { get; init; } = "";
    public string BasePath { get; init; } = "";

    /// <summary>Content search ("grep") rather than name/metadata search.</summary>
    public bool Content { get; init; }

    public SearchStatus Status { get; set; } = SearchStatus.Running;
    public List<FileEntry> Results { get; } = [];

    /// <summary>Relevance score per result (same order as <see cref="Results"/>).</summary>
    public Dictionary<FileEntry, int> Scores { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Content matches per file result.</summary>
    public Dictionary<FileEntry, List<ContentMatch>> Matches { get; } = new(ReferenceEqualityComparer.Instance);

    public List<SearchCoverage> Coverage { get; } = [];
    public List<string> Errors { get; } = [];
    public int Scanned { get; set; }
    public int FilesRead { get; set; }
    public int ResultLimit { get; init; } = 5000;
    public bool LimitReached { get; set; }
    public long StartedAt { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public long? FinishedAt { get; set; }
    public CancellationTokenSource Cancellation { get; } = new();

    /// <summary>Completes when the search has finished (any status).</summary>
    public Task Completion { get; set; } = Task.CompletedTask;

    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();

    public bool IsRunning => Status == SearchStatus.Running;

    public string StatusText => Status switch
    {
        SearchStatus.Running => $"Searching… {Results.Count:N0} found, {Scanned:N0} scanned",
        SearchStatus.Complete => $"{Results.Count:N0} found — complete",
        SearchStatus.Partial => $"{Results.Count:N0} found — partial results",
        SearchStatus.Cancelled => $"{Results.Count:N0} found — stopped before finishing",
        _ => "Search failed",
    };
}
