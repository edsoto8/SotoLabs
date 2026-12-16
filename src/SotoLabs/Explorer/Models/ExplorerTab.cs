namespace SotoLabs.Explorer.Models;

/// <summary>
/// An application tab. Each tab has one pane, or two in dual-pane view; every pane keeps its own
/// location, history, selection, sort, filter, view mode and scroll position.
/// </summary>
public sealed class ExplorerTab
{
    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    public List<PaneState> Panes { get; } = [new PaneState()];

    public bool DualPane => Panes.Count > 1;

    public int ActivePaneIndex { get; set; }

    public PaneState ActivePane => Panes[Math.Clamp(ActivePaneIndex, 0, Panes.Count - 1)];

    public string Title
    {
        get
        {
            var t = ActivePane.Title;
            return string.IsNullOrEmpty(t) ? "Location" : t;
        }
    }
}

// ---- persisted workspace (tabs restored after a refresh) -------------------------------------

public sealed class WorkspaceSnapshot
{
    public List<TabSnapshot> Tabs { get; set; } = [];
    public int ActiveTab { get; set; }
    public List<TabSnapshot> ClosedTabs { get; set; } = [];
}

public sealed class TabSnapshot
{
    public List<PaneSnapshot> Panes { get; set; } = [];
    public int ActivePane { get; set; }
}

public sealed class PaneSnapshot
{
    public PaneLocation Location { get; set; } = PaneLocation.None;
    public string? Selected { get; set; }
    public double ScrollTop { get; set; }
    public SortColumn SortBy { get; set; }
    public bool SortDescending { get; set; }
    public ViewMode ViewMode { get; set; }
    public string? Filter { get; set; }
    public List<HistoryEntry> Back { get; set; } = [];
    public List<HistoryEntry> Forward { get; set; } = [];

    public static PaneSnapshot From(PaneState pane) => new()
    {
        Location = pane.Location,
        Selected = pane.Current?.Name,
        ScrollTop = pane.ScrollTop,
        SortBy = pane.Sort.Column,
        SortDescending = pane.Sort.Descending,
        ViewMode = pane.ViewMode,
        Filter = string.IsNullOrEmpty(pane.FilterText) ? null : pane.FilterText,
        Back = pane.History.BackEntries.TakeLast(20).ToList(),
        Forward = pane.History.ForwardEntries.TakeLast(20).ToList(),
    };
}
