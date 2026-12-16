using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class SidebarModelTests
{
    private readonly SidebarModel model = new();

    private readonly List<MountedLocation> mounts =
    [
        Mount("dev", "Dev"),
        Mount("docs", "Docs", MountStatus.NeedsPermission),
        Mount("snap", "Snap", kind: MountKind.Snapshot),
    ];

    private readonly List<Bookmark> bookmarks =
    [
        new() { Id = "p1", Name = "Pinned one", RootId = "dev", Path = "a", Pinned = true, Order = 0 },
        new() { Id = "f1", Name = "Loose", RootId = "dev", Path = "x", Order = 1 },
        new() { Id = "f2", Name = "Work folder", RootId = "dev", Path = "y", Category = "Work", Order = 2 },
        new() { Id = "f3", Name = "Gone", RootId = "removed", Path = "z", Category = "Work", Order = 3 },
        new() { Id = "s1", Name = "PDFs", Type = BookmarkType.Search, Query = "ext:pdf", Order = 4 },
    ];

    private readonly List<HistoryItem> recent =
    [
        new() { RootId = "dev", Path = "Projects/SotoLabs", IsDirectory = true },
        new() { RootId = "unknown", Path = "x", IsDirectory = true },
        new() { RootId = "docs", Path = "", IsDirectory = true },
    ];

    private bool showHidden = true;

    private void Build() => model.Build(mounts, bookmarks, recent, id => id.ToUpperInvariant(), showHidden);

    private string[] Keys() => model.Nodes.Select(n => n.Key).ToArray();

    private SidebarNode Node(string key) => model.Nodes.Single(n => n.Key == key);

    [Fact]
    public void Build_lists_sections_in_order_with_default_expansion()
    {
        Build();
        Assert.Equal(
        [
            "s:pinned", "b:p1",
            "s:favorites", "b:f1", "c:Work", "b:f2", "b:f3",
            "s:searches", "b:s1",
            "s:smart",
            "s:locations", "m:dev", "m:docs", "m:snap",
            "s:recent",
        ], Keys());
        Assert.Equal("1", Node("s:pinned").Badge);
        Assert.Equal("3", Node("s:favorites").Badge);
        Assert.Equal(SidebarModel.SmartLocations.Count.ToString(), Node("s:smart").Badge);
        Assert.False(Node("s:smart").Expanded);
        Assert.Equal("2", Node("s:recent").Badge);
        Assert.Equal("s:pinned", model.CursorKey);
    }

    [Fact]
    public void Nodes_describe_bookmarks_and_mounts()
    {
        Build();
        var pinned = Node("b:p1");
        Assert.Equal(SidebarNodeKind.Bookmark, pinned.Kind);
        Assert.Equal("1", pinned.Badge);
        Assert.Equal("DEV/a", pinned.Title);
        Assert.Equal(1, pinned.Depth);
        Assert.Equal(2, Node("b:f2").Depth);
        Assert.Equal(SidebarNodeKind.SavedSearch, Node("b:s1").Kind);
        Assert.Equal("Saved search: ext:pdf", Node("b:s1").Title);
        Assert.False(Node("b:s1").Warning);

        var gone = Node("b:f3");
        Assert.True(gone.Warning);
        Assert.Contains("location removed", gone.Title);

        var docs = Node("m:docs");
        Assert.False(docs.Expandable);
        Assert.True(docs.Warning);
        Assert.Equal("Reconnect", docs.Badge);
        Assert.Equal("Snapshot", Node("m:snap").Badge);
        Assert.Equal("snapshot", Node("m:snap").Icon);
        Assert.Equal("drive", Node("m:dev").Icon);
        Assert.True(Node("m:dev").Expandable);
    }

    [Fact]
    public void A_bookmark_into_an_unavailable_location_is_flagged()
    {
        bookmarks.Add(new Bookmark { Id = "d1", Name = "In docs", RootId = "docs", Path = "p", Order = 5 });
        Build();
        Assert.True(Node("b:d1").Warning);
        Assert.Contains("Permission needed", Node("b:d1").Title);
    }

    [Fact]
    public void Only_the_first_nine_pinned_bookmarks_get_number_badges()
    {
        bookmarks.Clear();
        for (var i = 0; i < 11; i++) bookmarks.Add(new Bookmark { Id = "p" + i, Name = "P" + i, RootId = "dev", Path = "p" + i, Pinned = true, Order = i });
        Build();
        var pinned = model.Nodes.Where(n => n.Kind == SidebarNodeKind.Bookmark).ToList();
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", null, null], pinned.Select(n => n.Badge));
    }

    [Fact]
    public void Expanding_a_mount_shows_loading_then_its_folders()
    {
        model.SetExpanded(SidebarModel.MountKey("dev"), true);
        Build();
        var placeholder = model.Nodes[Array.IndexOf(Keys(), "m:dev") + 1];
        Assert.Equal(SidebarNodeKind.Placeholder, placeholder.Kind);
        Assert.Equal("Loading…", placeholder.Label);
        Assert.False(placeholder.Focusable);

        Assert.True(model.NeedsChildren("m:dev"));
        model.BeginLoading("m:dev");
        Assert.True(model.IsLoading("m:dev"));
        Assert.False(model.NeedsChildren("m:dev"));
        model.SetChildren("m:dev", ["Projects", ".git", "Other"]);
        Assert.False(model.IsLoading("m:dev"));
        Assert.False(model.NeedsChildren("m:dev"));
        Build();
        var folders = model.Nodes.Where(n => n.Kind == SidebarNodeKind.Folder).ToList();
        Assert.Equal(["Projects", ".git", "Other"], folders.Select(f => f.Label));
        Assert.All(folders, f => Assert.Equal("m:dev", f.ParentKey));
        Assert.All(folders, f => Assert.Equal(2, f.Depth));
        Assert.Equal("f:dev\0Projects", folders[0].Key);
        Assert.Equal("Projects", folders[0].Path);

        showHidden = false;
        Build();
        Assert.DoesNotContain(model.Nodes, n => n.Label == ".git");
    }

    [Fact]
    public void A_folder_that_cannot_be_read_shows_an_error_placeholder()
    {
        model.SetExpanded("m:dev", true);
        model.SetChildren("m:dev", null);
        Build();
        Assert.Contains(model.Nodes, n => n.Kind == SidebarNodeKind.Placeholder && n.Label == "Can't read this folder");
    }

    [Fact]
    public void Unavailable_mounts_never_expand()
    {
        model.SetExpanded("m:docs", true);
        model.SetChildren("m:docs", ["secret"]);
        Build();
        Assert.False(Node("m:docs").Expanded);
        Assert.DoesNotContain(model.Nodes, n => n.Label == "secret");
    }

    [Fact]
    public void Reveal_expands_the_ancestors_of_a_folder()
    {
        model.SetExpanded("s:locations", false);
        model.Reveal("dev", "Projects/SotoLabs/src");
        Assert.True(model.IsExpanded("s:locations"));
        Assert.True(model.IsExpanded("m:dev"));
        Assert.True(model.IsExpanded(SidebarModel.FolderKey("dev", "Projects")));
        Assert.True(model.IsExpanded(SidebarModel.FolderKey("dev", "Projects/SotoLabs")));
        Assert.False(model.IsExpanded(SidebarModel.FolderKey("dev", "Projects/SotoLabs/src")));

        model.SetChildren("m:dev", ["Projects"]);
        model.SetChildren(SidebarModel.FolderKey("dev", "Projects"), ["SotoLabs", "Other"]);
        Build();
        var soto = Node(SidebarModel.FolderKey("dev", "Projects/SotoLabs"));
        Assert.Equal(3, soto.Depth);
        Assert.Equal("folder-open", soto.Icon);
        Assert.Equal(SidebarModel.FolderKey("dev", "Projects"), soto.ParentKey);
        // Its own children are not loaded yet.
        Assert.Equal(SidebarNodeKind.Placeholder, model.Nodes[model.Nodes.IndexOf(soto) + 1].Kind);
        Assert.Equal(4, model.Nodes[model.Nodes.IndexOf(soto) + 1].Depth);
    }

    [Fact]
    public void Keys_for_roots_and_folders()
    {
        Assert.Equal("m:r", SidebarModel.FolderKey("r", ""));
        Assert.Equal(SidebarModel.MountKey("r"), SidebarModel.FolderKey("r", ""));
        Assert.Equal("f:r\0a/b", SidebarModel.FolderKey("r", "a/b"));
    }

    [Fact]
    public void InvalidateChildren_forgets_one_root_or_all()
    {
        model.SetExpanded("m:dev", true);
        model.SetExpanded("m:snap", true);
        model.SetChildren("m:dev", ["a"]);
        model.SetChildren(SidebarModel.FolderKey("dev", "a"), ["b"]);
        model.SetChildren("m:snap", ["c"]);
        model.InvalidateChildren("dev");
        Assert.True(model.NeedsChildren("m:dev"));
        Assert.False(model.NeedsChildren("m:snap"));
        model.InvalidateChildren();
        Assert.True(model.NeedsChildren("m:snap"));
    }

    [Fact]
    public void Move_steps_over_focusable_nodes_and_clamps()
    {
        model.SetExpanded("m:dev", true); // adds a non-focusable "Loading…" placeholder
        Build();
        var focusable = model.Nodes.Where(n => n.Focusable).Select(n => n.Key).ToList();
        var visited = new List<string> { model.CursorKey! };
        for (var i = 0; i < 40; i++)
        {
            model.Move(1);
            visited.Add(model.CursorKey!);
        }

        Assert.Equal(focusable, visited.Distinct());
        Assert.Equal(focusable[^1], model.CursorKey);
        model.Move(-1000);
        Assert.Equal(focusable[0], model.CursorKey);
        model.MoveToEdge(last: true);
        Assert.Equal("s:recent", model.CursorKey);
        model.MoveToEdge(last: false);
        Assert.Equal("s:pinned", model.CursorKey);
    }

    [Fact]
    public void Cursor_survives_rebuilds_while_its_node_exists()
    {
        Build();
        model.CursorKey = "b:f2";
        Build();
        Assert.Equal("b:f2", model.CursorKey);
        bookmarks.RemoveAll(b => b.Id == "f2");
        Build();
        Assert.Equal("s:pinned", model.CursorKey);
        model.CursorKey = "nonsense";
        model.Move(1);
        Assert.Equal("s:pinned", model.CursorKey);
    }

    [Fact]
    public void Right_expands_then_enters_left_collapses_then_goes_to_parent()
    {
        Build();
        model.CursorKey = "s:smart";
        Assert.True(model.ExpandOrEnter());
        Assert.True(model.IsExpanded("s:smart"));
        Build();
        Assert.True(model.ExpandOrEnter());
        Assert.Equal("q:recent", model.CursorKey);
        Assert.False(model.ExpandOrEnter()); // smart locations are leaves

        model.CollapseOrParent();
        Assert.Equal("s:smart", model.CursorKey);
        model.CollapseOrParent();
        Assert.False(model.IsExpanded("s:smart"));
    }

    [Fact]
    public void Categories_are_open_by_default_and_collapse_by_label()
    {
        Build();
        model.CursorKey = "b:f2";
        model.CollapseOrParent();
        Assert.Equal("c:Work", model.CursorKey);
        model.CollapseOrParent();
        Assert.True(model.IsExpanded("cc:Work")); // the set records collapsed categories
        Build();
        Assert.False(Node("c:Work").Expanded);
        Assert.DoesNotContain("b:f2", Keys());
        Assert.True(model.ExpandOrEnter());
        Build();
        Assert.Contains("b:f2", Keys());
    }

    [Fact]
    public void TypeAhead_searches_forward_and_wraps()
    {
        Build();
        Assert.True(model.TypeAhead("sma"));
        Assert.Equal("s:smart", model.CursorKey);
        Assert.True(model.TypeAhead("p"));
        Assert.Equal("s:pinned", model.CursorKey);
        Assert.True(model.TypeAhead("P"));
        Assert.Equal("b:p1", model.CursorKey);
        Assert.False(model.TypeAhead("zzz"));
        Assert.Equal("b:p1", model.CursorKey);
    }

    [Fact]
    public void Recent_folders_skip_unknown_locations_and_are_limited()
    {
        model.SetExpanded("s:recent", true);
        Build();
        var nodes = model.Nodes.Where(n => n.Kind == SidebarNodeKind.Recent).ToList();
        Assert.Equal(["SotoLabs", "DOCS"], nodes.Select(n => n.Label));
        Assert.False(nodes[0].Muted);
        Assert.True(nodes[1].Muted);
        Assert.Equal("DEV/Projects/SotoLabs", nodes[0].Title);

        for (var i = 0; i < 20; i++) recent.Add(new HistoryItem { RootId = "dev", Path = "r" + i });
        Build();
        Assert.Equal(8, model.Nodes.Count(n => n.Kind == SidebarNodeKind.Recent));
    }

    [Fact]
    public void Empty_sections_are_hidden_but_Locations_always_shows()
    {
        model.Build([], [], [], id => id, true);
        Assert.Equal(["s:smart", "s:locations"], Keys());
        Assert.Null(Node("s:locations").Badge);
    }

    [Fact]
    public void Version_changes_with_every_mutation()
    {
        var v = model.Version;
        Build();
        Assert.True(model.Version > v);
        v = model.Version;
        model.Move(1);
        model.Toggle(Node("s:pinned"));
        model.Touch();
        Assert.Equal(v + 3, model.Version);
    }

    [Fact]
    public void Malicious_names_are_labels_not_markup()
    {
        bookmarks.Clear();
        for (var i = 0; i < MaliciousNames.Length; i++)
        {
            bookmarks.Add(new Bookmark { Id = "m" + i, Name = MaliciousNames[i], RootId = "dev", Path = MaliciousNames[i], Order = i });
        }

        model.SetExpanded("m:dev", true);
        model.SetChildren("m:dev", [.. MaliciousNames]);
        Build();
        Assert.Equal(MaliciousNames, model.Nodes.Where(n => n.Kind == SidebarNodeKind.Bookmark).Select(n => n.Label));
        Assert.Equal(MaliciousNames, model.Nodes.Where(n => n.Kind == SidebarNodeKind.Folder).Select(n => n.Label));
        Assert.True(model.TypeAhead("<script>"));
    }
}
