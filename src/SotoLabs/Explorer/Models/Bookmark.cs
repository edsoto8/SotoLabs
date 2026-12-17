namespace SotoLabs.Explorer.Models;

public enum BookmarkType
{
    Folder,
    File,

    /// <summary>A saved search (smart location): re-runs <see cref="Bookmark.Query"/> when opened.</summary>
    Search,
}

/// <summary>
/// A favorite location. Removing a bookmark only removes this record; it never touches the
/// file or folder it points to.
/// </summary>
public sealed class Bookmark
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public string RootId { get; set; } = "";
    public string Path { get; set; } = "";
    public BookmarkType Type { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }
    public string? Category { get; set; }
    public long CreatedAt { get; set; }
    public long LastAccessedAt { get; set; }
    public int AccessCount { get; set; }

    /// <summary>Optional custom shortcut combo (e.g. "alt+shift+d").</summary>
    public string? Shortcut { get; set; }

    /// <summary>Pinned bookmarks get Alt+1…9 in order.</summary>
    public bool Pinned { get; set; }

    /// <summary>Display order within its category / the pinned list.</summary>
    public int Order { get; set; }

    // Saved search fields.
    public string? Query { get; set; }
    public SearchScope Scope { get; set; } = SearchScope.AllLocations;
    public SortColumn? SortBy { get; set; }
    public bool SortDescending { get; set; }

    public Bookmark Clone() => (Bookmark)MemberwiseClone();
}

/// <summary>Where a search looks.</summary>
public enum SearchScope
{
    /// <summary>Only the entries listed in the current directory.</summary>
    CurrentFolder,

    /// <summary>The current directory and everything below it.</summary>
    Subtree,

    /// <summary>Every connected mounted location.</summary>
    AllLocations,
}
