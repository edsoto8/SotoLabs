namespace SotoLabs.Explorer.Models;

/// <summary>
/// Where a pane is: a folder in a mounted location, or the results of a search.
/// </summary>
public sealed record PaneLocation
{
    public string RootId { get; init; } = "";
    public string Path { get; init; } = "";

    /// <summary>Set for search results; the folder fields then describe the search base.</summary>
    public string? Query { get; init; }

    public SearchScope Scope { get; init; } = SearchScope.Subtree;

    /// <summary>For saved searches: the bookmark's name, shown instead of the query.</summary>
    public string? Title { get; init; }

    /// <summary>Search inside file contents (opt-in); the free text is the content pattern.</summary>
    public bool Content { get; init; }

    public bool IsSearch => Query is not null;

    public bool IsEmpty => RootId.Length == 0 && Query is null;

    public static PaneLocation Folder(string rootId, string path) => new() { RootId = rootId, Path = path };

    public static PaneLocation Search(string query, SearchScope scope, string rootId = "", string path = "", string? title = null) =>
        new() { Query = query, Scope = scope, RootId = rootId, Path = path, Title = title };

    public static readonly PaneLocation None = new();
}

/// <summary>A history entry remembers where the user was and what they were looking at.</summary>
public sealed record HistoryEntry(PaneLocation Location, string? SelectedName, double ScrollTop);

/// <summary>Back/forward stacks for one pane. Bounded so stored workspaces stay small.</summary>
public sealed class NavigationHistory
{
    public const int MaxEntries = 50;

    private readonly List<HistoryEntry> back = [];
    private readonly List<HistoryEntry> forward = [];

    public bool CanGoBack => back.Count > 0;
    public bool CanGoForward => forward.Count > 0;
    public IReadOnlyList<HistoryEntry> BackEntries => back;
    public IReadOnlyList<HistoryEntry> ForwardEntries => forward;

    /// <summary>Records leaving <paramref name="current"/> for a new location; clears forward history.</summary>
    public void Push(HistoryEntry current)
    {
        if (current.Location.IsEmpty) return;
        back.Add(current);
        if (back.Count > MaxEntries) back.RemoveAt(0);
        forward.Clear();
    }

    /// <summary>Returns the entry to go back to, recording <paramref name="current"/> for Forward.</summary>
    public HistoryEntry? Back(HistoryEntry current)
    {
        if (back.Count == 0) return null;
        var target = back[^1];
        back.RemoveAt(back.Count - 1);
        if (!current.Location.IsEmpty) forward.Add(current);
        return target;
    }

    public HistoryEntry? Forward(HistoryEntry current)
    {
        if (forward.Count == 0) return null;
        var target = forward[^1];
        forward.RemoveAt(forward.Count - 1);
        if (!current.Location.IsEmpty) back.Add(current);
        return target;
    }

    /// <summary>Removes entries that point into a location that was unmounted.</summary>
    public void RemoveRoot(string rootId)
    {
        back.RemoveAll(e => e.Location.RootId == rootId && !e.Location.IsSearch);
        forward.RemoveAll(e => e.Location.RootId == rootId && !e.Location.IsSearch);
    }

    public void Load(IEnumerable<HistoryEntry> backEntries, IEnumerable<HistoryEntry> forwardEntries)
    {
        back.Clear();
        forward.Clear();
        back.AddRange(backEntries.TakeLast(MaxEntries));
        forward.AddRange(forwardEntries.TakeLast(MaxEntries));
    }

    public NavigationHistory Clone()
    {
        var copy = new NavigationHistory();
        copy.Load(back, forward);
        return copy;
    }
}
