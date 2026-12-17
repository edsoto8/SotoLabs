namespace SotoLabs.Explorer.Models;

public enum ExplorerTheme
{
    System,
    Light,
    Dark,
}

public enum Density
{
    Compact,
    Comfortable,
}

public enum OpenBehavior
{
    /// <summary>Click selects, double-click opens (Windows / Finder).</summary>
    DoubleClick,

    /// <summary>Single click opens.</summary>
    SingleClick,
}

/// <summary>Preferences, stored in localStorage as JSON. Every value is normalized on load.</summary>
public sealed class ExplorerSettings
{
    // Appearance
    public ExplorerTheme Theme { get; set; } = ExplorerTheme.System;
    public Density Density { get; set; } = Density.Compact;
    public int FontSize { get; set; } = 13;
    public ViewMode DefaultView { get; set; } = ViewMode.Details;
    public bool ShowIcons { get; set; } = true;
    public bool ShowSidebar { get; set; } = true;
    public bool ShowPreview { get; set; }
    public int SidebarWidth { get; set; } = 250;
    public int PreviewWidth { get; set; } = 380;
    public List<ColumnSetting> Columns { get; set; } = ColumnSetting.Defaults();

    // Navigation
    /// <summary>Bookmark id of the default startup location, or null for "last location".</summary>
    public string? StartupBookmarkId { get; set; }
    public bool RestoreTabs { get; set; } = true;
    public bool FoldersFirst { get; set; } = true;
    public bool ShowHidden { get; set; } = true;
    public OpenBehavior OpenBehavior { get; set; } = OpenBehavior.DoubleClick;
    public bool VimMode { get; set; }

    /// <summary>User shortcut overrides: command id → combos (empty list = unbound).</summary>
    public Dictionary<string, List<string>> Shortcuts { get; set; } = [];

    // Search
    public SearchScope DefaultSearchScope { get; set; } = SearchScope.Subtree;
    public bool FuzzyMatching { get; set; } = true;
    public bool IndexOnStartup { get; set; }

    /// <summary>Build a metadata index when a folder is added, so Quick Open can find any file by name.</summary>
    public bool IndexNewLocations { get; set; } = true;
    public List<string> IndexExclusions { get; set; } = [.. DefaultExclusions];
    public int ContentSearchMaxFileKb { get; set; } = 1024;
    public int ContentSearchMaxFiles { get; set; } = 5000;
    public bool ContentRegex { get; set; }
    public bool ContentMatchCase { get; set; }
    public bool ContentWholeWord { get; set; }

    // Privacy
    public bool HistoryEnabled { get; set; } = true;

    // Preview
    public int PreviewMaxKb { get; set; } = 2048;
    public int PreviewFontSize { get; set; } = 13;
    public bool PreviewWrap { get; set; }
    public bool PreviewHighlight { get; set; } = true;

    // Performance
    public int SearchConcurrency { get; set; } = 6;
    public int IndexBatchSize { get; set; } = 2000;
    public bool Thumbnails { get; set; } = true;

    public static readonly string[] DefaultExclusions = [".git", "node_modules", "bin", "obj", ".vs", "dist", "build"];

    public ExplorerSettings Normalize()
    {
        if (!Enum.IsDefined(Theme)) Theme = ExplorerTheme.System;
        if (!Enum.IsDefined(Density)) Density = Density.Compact;
        if (!Enum.IsDefined(DefaultView)) DefaultView = ViewMode.Details;
        if (!Enum.IsDefined(OpenBehavior)) OpenBehavior = OpenBehavior.DoubleClick;
        if (!Enum.IsDefined(DefaultSearchScope)) DefaultSearchScope = SearchScope.Subtree;
        FontSize = Math.Clamp(FontSize, 10, 20);
        SidebarWidth = Math.Clamp(SidebarWidth, 160, 600);
        PreviewWidth = Math.Clamp(PreviewWidth, 220, 1200);
        PreviewMaxKb = Math.Clamp(PreviewMaxKb, 64, 20 * 1024);
        PreviewFontSize = Math.Clamp(PreviewFontSize, 9, 24);
        ContentSearchMaxFileKb = Math.Clamp(ContentSearchMaxFileKb, 16, 10 * 1024);
        ContentSearchMaxFiles = Math.Clamp(ContentSearchMaxFiles, 10, 100_000);
        SearchConcurrency = Math.Clamp(SearchConcurrency, 1, 16);
        IndexBatchSize = Math.Clamp(IndexBatchSize, 100, 10_000);
        IndexExclusions = (IndexExclusions ?? []).OfType<string>().Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Stored JSON may hold nulls (hand-edited or corrupted storage); drop them instead of crashing later.
        Shortcuts = (Shortcuts ?? []).Where(kv => kv.Value is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.OfType<string>().ToList(), StringComparer.Ordinal);

        // Columns: keep known columns once each, add any missing, keep widths sane.
        var columns = (Columns ?? []).Where(c => c is not null && Enum.IsDefined(c.Column)).DistinctBy(c => c.Column).ToList();
        foreach (var d in ColumnSetting.Defaults())
        {
            if (columns.All(c => c.Column != d.Column)) columns.Add(d);
        }

        foreach (var c in columns) c.Width = Math.Clamp(c.Width, 48, 1200);
        columns.First(c => c.Column == ListColumn.Name).Visible = true;
        Columns = columns;
        return this;
    }

    public ExplorerSettings Clone()
    {
        var copy = (ExplorerSettings)MemberwiseClone();
        copy.Columns = Columns.Select(c => c.Clone()).ToList();
        copy.Shortcuts = Shortcuts.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
        copy.IndexExclusions = [.. IndexExclusions];
        return copy;
    }
}
