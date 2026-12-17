using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public enum SidebarNodeKind
{
    Section,
    Category,
    Bookmark,
    SavedSearch,
    Smart,
    Mount,
    Folder,
    Recent,
    Placeholder,
}

public sealed class SidebarNode
{
    public required string Key { get; init; }
    public required SidebarNodeKind Kind { get; init; }
    public required string Label { get; init; }
    public int Depth { get; init; }
    public bool Expandable { get; init; }
    public bool Expanded { get; init; }
    public string Icon { get; init; } = "folder";
    public string? Badge { get; init; }
    public string? Title { get; init; }
    public string? ParentKey { get; init; }
    public string RootId { get; init; } = "";
    public string Path { get; init; } = "";
    public Bookmark? Bookmark { get; init; }
    public MountedLocation? Mount { get; init; }
    public SmartLocation? Smart { get; init; }
    public bool Muted { get; init; }
    public bool Warning { get; init; }

    public bool Focusable => Kind != SidebarNodeKind.Placeholder;
}

/// <summary>A built-in saved search shown under "Smart locations".</summary>
public sealed record SmartLocation(string Id, string Name, string Query, SortColumn Sort, bool Descending, string Icon = "smart");

/// <summary>
/// The sidebar as a flat, keyboard-navigable tree: Pinned, Favorites (by category), Saved searches,
/// Smart locations, Locations (each mount expands into its folders) and Recent folders.
/// </summary>
public sealed class SidebarModel
{
    public static readonly IReadOnlyList<SmartLocation> SmartLocations =
    [
        new("recent", "Recently modified", "type:file modified:last7days", SortColumn.Modified, true, "clock"),
        new("large", "Large files (> 100 MB)", "size:>100MB", SortColumn.Size, true),
        new("source", "Recently modified source", "type:code modified:last7days", SortColumn.Modified, true),
        new("pdf", "All PDFs", "ext:pdf", SortColumn.Name, false),
        new("cs", "All C# files", "ext:cs", SortColumn.Name, false),
        new("sql", "All SQL scripts", "ext:sql", SortColumn.Name, false),
        new("md", "All Markdown documents", "ext:md,markdown", SortColumn.Name, false),
        new("images", "Images", "type:image", SortColumn.Modified, true),
    ];

    private readonly HashSet<string> expanded = new(StringComparer.Ordinal) { "s:pinned", "s:favorites", "s:locations", "s:searches" };
    private readonly HashSet<string> loading = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>?> children = new(StringComparer.Ordinal); // folder key → child folder names (null = failed)

    public List<SidebarNode> Nodes { get; private set; } = [];

    public string? CursorKey { get; set; }

    /// <summary>Key of the folder currently shown in the active pane.</summary>
    public string? ActiveKey { get; set; }

    public int Version { get; private set; }

    public SidebarNode? Cursor => Nodes.FirstOrDefault(n => n.Key == CursorKey);

    public static string MountKey(string rootId) => "m:" + rootId;

    public static string FolderKey(string rootId, string path) => path.Length == 0 ? MountKey(rootId) : "f:" + rootId + "\0" + path;

    public bool IsExpanded(string key) => expanded.Contains(key);

    public bool IsLoading(string key) => loading.Contains(key);

    public void SetExpanded(string key, bool value)
    {
        if (value) expanded.Add(key);
        else expanded.Remove(key);
    }

    public bool NeedsChildren(string key) => expanded.Contains(key) && !children.ContainsKey(key) && !loading.Contains(key);

    public void BeginLoading(string key) => loading.Add(key);

    public void SetChildren(string key, List<string>? names)
    {
        loading.Remove(key);
        children[key] = names;
    }

    /// <summary>Forgets loaded children (refresh, unmount, permission change).</summary>
    public void InvalidateChildren(string? rootId = null)
    {
        if (rootId is null)
        {
            children.Clear();
            return;
        }

        foreach (var key in children.Keys.Where(k => k == MountKey(rootId) || k.StartsWith("f:" + rootId + "\0", StringComparison.Ordinal)).ToList())
        {
            children.Remove(key);
        }
    }

    /// <summary>Expands the tree down to a folder (reveal current location).</summary>
    public void Reveal(string rootId, string path)
    {
        expanded.Add("s:locations");
        expanded.Add(MountKey(rootId));
        var segments = EntryPath.Segments(path);
        for (var i = 1; i < segments.Length; i++) expanded.Add(FolderKey(rootId, string.Join('/', segments.Take(i))));
    }

    public void Build(IReadOnlyList<MountedLocation> mounts, IReadOnlyList<Bookmark> bookmarks, IReadOnlyList<HistoryItem> recent,
        Func<string, string> rootName, bool showHidden)
    {
        var nodes = new List<SidebarNode>();
        var pinned = bookmarks.Where(b => b.Pinned).OrderBy(b => b.Order).ToList();
        var favorites = bookmarks.Where(b => !b.Pinned && b.Type != BookmarkType.Search).ToList();
        var searches = bookmarks.Where(b => !b.Pinned && b.Type == BookmarkType.Search).OrderBy(b => b.Order).ToList();
        var mountIds = mounts.ToDictionary(m => m.Id);

        void Section(string id, string label, int count, Action body, bool always = false)
        {
            if (count == 0 && !always) return;
            var key = "s:" + id;
            var open = expanded.Contains(key);
            nodes.Add(new SidebarNode { Key = key, Kind = SidebarNodeKind.Section, Label = label, Expandable = true, Expanded = open, Badge = count > 0 ? count.ToString() : null });
            if (open) body();
        }

        SidebarNode BookmarkNode(Bookmark b, int depth, string? badge)
        {
            var mount = mountIds.GetValueOrDefault(b.RootId);
            var unavailable = b.Type != BookmarkType.Search && (mount is null || !mount.IsAvailable);
            var where = b.Type == BookmarkType.Search ? $"Saved search: {b.Query}" : EntryPath.Display(rootName(b.RootId), b.Path);
            return new SidebarNode
            {
                Key = "b:" + b.Id,
                Kind = b.Type == BookmarkType.Search ? SidebarNodeKind.SavedSearch : SidebarNodeKind.Bookmark,
                Label = b.Name,
                Depth = depth,
                Icon = b.Icon ?? (b.Type == BookmarkType.Search ? "smart" : b.Type == BookmarkType.File ? "file" : "folder"),
                Bookmark = b,
                RootId = b.RootId,
                Path = b.Path,
                Badge = badge,
                Warning = unavailable,
                Title = unavailable
                    ? $"{where} — {(mount is null ? "location removed — repair or remove this bookmark" : mount.StatusText)}"
                    : where,
            };
        }

        Section("pinned", "Pinned", pinned.Count, () =>
        {
            for (var i = 0; i < pinned.Count; i++) nodes.Add(BookmarkNode(pinned[i], 1, i < 9 ? (i + 1).ToString() : null));
        });

        Section("favorites", "Favorites", favorites.Count, () =>
        {
            foreach (var group in favorites.GroupBy(b => b.Category ?? "").OrderBy(g => g.Key.Length == 0 ? 0 : 1).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var depth = 1;
                if (group.Key.Length > 0)
                {
                    var key = "c:" + group.Key;
                    var open = !expanded.Contains("cc:" + group.Key);
                    nodes.Add(new SidebarNode { Key = key, Kind = SidebarNodeKind.Category, Label = group.Key, Depth = 1, Expandable = true, Expanded = open, Icon = "folder" });
                    if (!open) continue;
                    depth = 2;
                }

                foreach (var b in group.OrderBy(b => b.Order)) nodes.Add(BookmarkNode(b, depth, null));
            }
        });

        Section("searches", "Saved searches", searches.Count, () =>
        {
            foreach (var b in searches) nodes.Add(BookmarkNode(b, 1, null));
        });

        Section("smart", "Smart locations", SmartLocations.Count, () =>
        {
            foreach (var s in SmartLocations)
            {
                nodes.Add(new SidebarNode { Key = "q:" + s.Id, Kind = SidebarNodeKind.Smart, Label = s.Name, Depth = 1, Icon = s.Icon, Smart = s, Title = s.Query + " — all locations" });
            }
        });

        Section("locations", "Locations", mounts.Count, () =>
        {
            foreach (var m in mounts)
            {
                var key = MountKey(m.Id);
                var open = expanded.Contains(key) && m.IsAvailable;
                nodes.Add(new SidebarNode
                {
                    Key = key,
                    Kind = SidebarNodeKind.Mount,
                    Label = m.DisplayName,
                    Depth = 1,
                    Expandable = m.IsAvailable,
                    Expanded = open,
                    Icon = m.Kind == MountKind.Snapshot ? "snapshot" : "drive",
                    Mount = m,
                    RootId = m.Id,
                    Warning = !m.IsAvailable,
                    Badge = m.Status == MountStatus.NeedsPermission ? "Reconnect" : m.Kind == MountKind.Snapshot ? "Snapshot" : null,
                    Title = $"{m.DisplayName} — {m.StatusText}",
                });
                if (open) AddFolders(nodes, m.Id, "", 2, showHidden);
            }
        }, always: true);

        var recentFolders = recent.Where(r => mountIds.ContainsKey(r.RootId)).Take(8).ToList();
        Section("recent", "Recent", recentFolders.Count, () =>
        {
            foreach (var r in recentFolders)
            {
                nodes.Add(new SidebarNode
                {
                    Key = "r:" + r.RootId + "\0" + r.Path,
                    Kind = SidebarNodeKind.Recent,
                    Label = r.Path.Length == 0 ? rootName(r.RootId) : EntryPath.Name(r.Path),
                    Depth = 1,
                    Icon = "clock",
                    RootId = r.RootId,
                    Path = r.Path,
                    Title = EntryPath.Display(rootName(r.RootId), r.Path),
                    Muted = !mountIds[r.RootId].IsAvailable,
                });
            }
        });

        Nodes = nodes;
        if (CursorKey is null || nodes.All(n => n.Key != CursorKey)) CursorKey = nodes.FirstOrDefault(n => n.Focusable)?.Key;
        Version++;
    }

    private void AddFolders(List<SidebarNode> nodes, string rootId, string path, int depth, bool showHidden)
    {
        var key = FolderKey(rootId, path);
        if (!children.TryGetValue(key, out var names))
        {
            nodes.Add(new SidebarNode { Key = key + "\0loading", Kind = SidebarNodeKind.Placeholder, Label = "Loading…", Depth = depth, Muted = true });
            return;
        }

        if (names is null)
        {
            nodes.Add(new SidebarNode { Key = key + "\0error", Kind = SidebarNodeKind.Placeholder, Label = "Can't read this folder", Depth = depth, Muted = true });
            return;
        }

        foreach (var name in names)
        {
            if (!showHidden && name.StartsWith('.')) continue;
            var childPath = EntryPath.Combine(path, name);
            var childKey = FolderKey(rootId, childPath);
            var open = expanded.Contains(childKey);
            nodes.Add(new SidebarNode
            {
                Key = childKey, Kind = SidebarNodeKind.Folder, Label = name, Depth = depth, Expandable = true, Expanded = open,
                Icon = open ? "folder-open" : "folder", RootId = rootId, Path = childPath, ParentKey = key,
            });
            if (open) AddFolders(nodes, rootId, childPath, depth + 1, showHidden);
        }
    }

    // ---- keyboard ----------------------------------------------------------------------------

    public void Move(int delta)
    {
        var focusable = Nodes.Where(n => n.Focusable).ToList();
        if (focusable.Count == 0) return;
        var i = focusable.FindIndex(n => n.Key == CursorKey);
        i = i < 0 ? 0 : Math.Clamp(i + delta, 0, focusable.Count - 1);
        CursorKey = focusable[i].Key;
        Version++;
    }

    public void MoveToEdge(bool last)
    {
        var focusable = Nodes.Where(n => n.Focusable).ToList();
        if (focusable.Count == 0) return;
        CursorKey = (last ? focusable[^1] : focusable[0]).Key;
        Version++;
    }

    /// <summary>Right arrow: expand, or step into the first child when already expanded.</summary>
    public bool ExpandOrEnter()
    {
        var node = Cursor;
        if (node is null || !node.Expandable) return false;
        if (!node.Expanded)
        {
            Toggle(node);
            return true;
        }

        var i = Nodes.IndexOf(node);
        if (i + 1 < Nodes.Count && Nodes[i + 1].Depth > node.Depth && Nodes[i + 1].Focusable) CursorKey = Nodes[i + 1].Key;
        Version++;
        return true;
    }

    /// <summary>Left arrow: collapse, or move to the parent node.</summary>
    public void CollapseOrParent()
    {
        var node = Cursor;
        if (node is null) return;
        if (node.Expandable && node.Expanded)
        {
            Toggle(node);
            return;
        }

        var i = Nodes.IndexOf(node);
        for (var j = i - 1; j >= 0; j--)
        {
            if (Nodes[j].Depth < node.Depth)
            {
                CursorKey = Nodes[j].Key;
                break;
            }
        }

        Version++;
    }

    public void Toggle(SidebarNode node)
    {
        if (node.Kind == SidebarNodeKind.Category)
        {
            // Categories are open by default, so the set records collapsed ones.
            var key = "cc:" + node.Label;
            if (!expanded.Remove(key)) expanded.Add(key);
        }
        else if (!expanded.Remove(node.Key))
        {
            expanded.Add(node.Key);
        }

        Version++;
    }

    /// <summary>Type-to-find among visible nodes.</summary>
    public bool TypeAhead(string prefix)
    {
        var focusable = Nodes.Where(n => n.Focusable).ToList();
        if (focusable.Count == 0) return false;
        var start = Math.Max(0, focusable.FindIndex(n => n.Key == CursorKey));
        for (var n = 1; n <= focusable.Count; n++)
        {
            var node = focusable[(start + n) % focusable.Count];
            if (node.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                CursorKey = node.Key;
                Version++;
                return true;
            }
        }

        return false;
    }

    public void Touch() => Version++;
}
