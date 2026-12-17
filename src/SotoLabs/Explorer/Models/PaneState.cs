using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Models;

/// <summary>
/// One file pane: where it is, what it lists, how that is sorted and filtered, and what is
/// selected. Navigation (loading) lives in <see cref="NavigationService"/>; this class is pure
/// state and selection logic so it can be unit-tested without a browser.
/// </summary>
public sealed class PaneState
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    public PaneLocation Location { get; set; } = PaneLocation.None;
    public NavigationHistory History { get; set; } = new();

    /// <summary>The listing shown for a folder location (null while loading or for searches).</summary>
    public DirectoryListing? Listing { get; set; }

    /// <summary>The search shown for a search location.</summary>
    public SearchRun? Search { get; set; }

    public bool Loading { get; set; }
    public string? Error { get; set; }
    public FsErrorKind ErrorKind { get; set; }

    public SortSpec Sort { get; set; } = new(SortColumn.Name, false);
    public ViewMode ViewMode { get; set; } = ViewMode.Details;

    /// <summary>Text of the filter box (Ctrl+F), in search-query syntax, applied to the current items.</summary>
    public string FilterText { get; private set; } = "";
    public SearchQuery? Filter { get; private set; }

    public double ScrollTop { get; set; }

    /// <summary>Raised whenever the visible items, selection or cursor change.</summary>
    public int Version { get; private set; }

    private List<FileEntry> source = [];
    private List<FileEntry> view = [];
    private readonly HashSet<string> selected = new(StringComparer.Ordinal);
    private readonly Dictionary<FileEntry, List<MatchRange>> highlights = new(ReferenceEqualityComparer.Instance);
    private Dictionary<FileEntry, int>? indexMap;

    /// <summary>The items as displayed: filtered and sorted.</summary>
    public IReadOnlyList<FileEntry> View => view;

    public int SourceCount => source.Count;

    /// <summary>Index in <see cref="View"/> of the focused item, or -1.</summary>
    public int Cursor { get; private set; } = -1;

    /// <summary>Range selection anchor (Shift+Arrow).</summary>
    public int Anchor { get; private set; } = -1;

    public FileEntry? Current => Cursor >= 0 && Cursor < view.Count ? view[Cursor] : null;

    public int SelectedCount => selected.Count;

    public static string KeyOf(FileEntry e) => e.RootId + "\0" + e.Path;

    public bool IsSelected(FileEntry e) => selected.Contains(KeyOf(e));

    /// <summary>Selected entries in view order; the focused item when nothing is explicitly selected.</summary>
    public IReadOnlyList<FileEntry> SelectedEntries
    {
        get
        {
            if (selected.Count == 0) return Current is { } c ? [c] : [];
            return view.Where(IsSelected).ToList();
        }
    }

    /// <summary>Position of an entry in <see cref="View"/> (virtualized rows need it), or -1.</summary>
    public int IndexOf(FileEntry e)
    {
        if (indexMap is null)
        {
            indexMap = new Dictionary<FileEntry, int>(view.Count, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < view.Count; i++) indexMap[view[i]] = i;
        }

        return indexMap.TryGetValue(e, out var index) ? index : -1;
    }

    /// <summary>The view as a collection (for Virtualize).</summary>
    public ICollection<FileEntry> ViewCollection => view;

    public IReadOnlyList<MatchRange>? HighlightsFor(FileEntry e) => highlights.TryGetValue(e, out var r) ? r : null;

    public void Touch() => Version++;

    // ---- items -------------------------------------------------------------------------------

    /// <summary>Replaces the items. Keeps the cursor on <paramref name="focusName"/> or the previous focused entry when possible.</summary>
    public void SetItems(IEnumerable<FileEntry> items, bool showHidden, string? focusName = null)
    {
        var previous = focusName ?? Current?.Name;
        var previousSelection = selected.ToHashSet();
        source = items.ToList();
        selected.Clear();
        Rebuild(showHidden, previous);
        // Keep selections that still exist (refresh, metadata reload).
        foreach (var e in view)
        {
            if (previousSelection.Contains(KeyOf(e))) selected.Add(KeyOf(e));
        }
    }

    public void Clear()
    {
        source = [];
        view = [];
        indexMap = null;
        selected.Clear();
        highlights.Clear();
        Cursor = Anchor = -1;
        Version++;
    }

    /// <summary>Re-applies filter and sort; keeps the cursor on the named entry if it is still visible.</summary>
    public void Rebuild(bool showHidden, string? focusName = null, Func<FileEntry, string>? locationOf = null)
    {
        var focusKey = focusName is null ? Current is { } c ? KeyOf(c) : null : null;
        highlights.Clear();
        var list = new List<FileEntry>(source.Count);
        foreach (var e in source)
        {
            if (!showHidden && e.IsHidden) continue;
            if (Filter is { IsEmpty: false } f)
            {
                var ranges = new List<MatchRange>();
                if (f.Evaluate(e, ranges) == 0) continue;
                if (ranges.Count > 0) highlights[e] = ranges;
            }

            list.Add(e);
        }

        EntrySorter.Sort(list, Sort, locationOf);
        view = list;
        indexMap = null;

        var index = -1;
        if (focusName is not null) index = view.FindIndex(e => e.Name == focusName);
        else if (focusKey is not null) index = view.FindIndex(e => KeyOf(e) == focusKey);
        Cursor = view.Count == 0 ? -1 : index >= 0 ? index : Math.Clamp(Cursor, 0, view.Count - 1);
        Anchor = Cursor;
        if (selected.Count > 0)
        {
            var visible = view.Select(KeyOf).ToHashSet(StringComparer.Ordinal);
            selected.RemoveWhere(k => !visible.Contains(k));
        }
        Version++;
    }

    public void SetFilter(string text, bool showHidden, bool fuzzy = true)
    {
        FilterText = text;
        Filter = string.IsNullOrWhiteSpace(text) ? null : SearchQuery.Parse(text, fuzzy: fuzzy);
        Rebuild(showHidden);
        if (Filter is not null && view.Count > 0) MoveTo(0, extend: false);
    }

    public void SetSort(SortSpec sort, bool showHidden, Func<FileEntry, string>? locationOf = null)
    {
        Sort = sort;
        Rebuild(showHidden, locationOf: locationOf);
    }

    // ---- cursor and selection --------------------------------------------------------------

    /// <summary>Moves the cursor. With <paramref name="extend"/>, selects the range from the anchor (Shift+Arrow).</summary>
    public void MoveTo(int index, bool extend)
    {
        if (view.Count == 0)
        {
            Cursor = Anchor = -1;
            Version++;
            return;
        }

        index = Math.Clamp(index, 0, view.Count - 1);
        if (extend)
        {
            if (Anchor < 0) Anchor = Cursor < 0 ? index : Cursor;
            selected.Clear();
            var (from, to) = Anchor <= index ? (Anchor, index) : (index, Anchor);
            for (var i = from; i <= to; i++) selected.Add(KeyOf(view[i]));
        }
        else
        {
            selected.Clear();
            Anchor = index;
        }

        Cursor = index;
        Version++;
    }

    public void MoveBy(int delta, bool extend) => MoveTo(Cursor < 0 ? (delta > 0 ? 0 : view.Count - 1) : Cursor + delta, extend);

    /// <summary>Ctrl+Space / Ctrl+Click: toggles one item without touching the rest.</summary>
    public void Toggle(int index)
    {
        if (index < 0 || index >= view.Count) return;
        // The implicitly selected cursor item becomes explicit when starting a multi-selection.
        if (selected.Count == 0 && Cursor >= 0 && Cursor != index) selected.Add(KeyOf(view[Cursor]));
        var key = KeyOf(view[index]);
        if (!selected.Remove(key)) selected.Add(key);
        Cursor = Anchor = index;
        Version++;
    }

    /// <summary>Mouse click semantics: plain, Ctrl/Cmd (toggle) or Shift (range).</summary>
    public void Click(int index, bool toggle, bool range)
    {
        if (range) MoveTo(index, extend: true);
        else if (toggle) Toggle(index);
        else MoveTo(index, extend: false);
    }

    /// <summary>
    /// Selects every visible item that is not selected and deselects the rest. With no explicit
    /// selection the cursor item counts as selected. The cursor stays where it is.
    /// </summary>
    public void InvertSelection()
    {
        var current = selected.Count > 0 ? new HashSet<string>(selected, StringComparer.Ordinal)
            : Cursor >= 0 && Cursor < view.Count ? new HashSet<string>([KeyOf(view[Cursor])], StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        selected.Clear();
        foreach (var e in view)
        {
            var key = KeyOf(e);
            if (!current.Contains(key)) selected.Add(key);
        }

        Anchor = Cursor;
        Version++;
    }

    public void SelectAll()
    {
        selected.Clear();
        foreach (var e in view) selected.Add(KeyOf(e));
        if (Cursor < 0 && view.Count > 0) Cursor = 0;
        Version++;
    }

    public void ClearSelection()
    {
        selected.Clear();
        Anchor = Cursor;
        Version++;
    }

    public bool FocusName(string name)
    {
        var i = view.FindIndex(e => e.Name == name);
        if (i < 0) return false;
        MoveTo(i, extend: false);
        return true;
    }

    public bool FocusEntry(FileEntry entry)
    {
        var key = KeyOf(entry);
        var i = view.FindIndex(e => KeyOf(e) == key);
        if (i < 0) return false;
        MoveTo(i, extend: false);
        return true;
    }

    /// <summary>
    /// Type-to-find: focuses the next item (after the cursor, wrapping) whose name starts with
    /// <paramref name="prefix"/>; falls back to a substring match.
    /// </summary>
    public bool TypeAhead(string prefix, bool restart)
    {
        if (view.Count == 0 || prefix.Length == 0) return false;
        var start = Cursor < 0 ? 0 : restart ? Cursor + 1 : Cursor;
        for (var n = 0; n < view.Count; n++)
        {
            var i = (start + n) % view.Count;
            if (view[i].Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                MoveTo(i, extend: false);
                return true;
            }
        }

        for (var n = 0; n < view.Count; n++)
        {
            var i = (start + n) % view.Count;
            if (view[i].Name.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            {
                MoveTo(i, extend: false);
                return true;
            }
        }

        return false;
    }

    public HistoryEntry Snapshot() => new(Location, Current?.Name, ScrollTop);

    public string Title => Location switch
    {
        { IsSearch: true, Title: { } t } => t,
        { IsSearch: true } l => $"Search: {l.Query}",
        { IsEmpty: true } => "Start",
        { Path.Length: 0 } => "",
        var l => EntryPath.Name(l.Path),
    };
}
