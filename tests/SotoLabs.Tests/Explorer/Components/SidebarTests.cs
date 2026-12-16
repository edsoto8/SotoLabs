using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class SidebarTests : ExplorerComponentTestContext
{
    private readonly List<Sidebar.NodeClick> clicks = [];
    private readonly List<Sidebar.NodeContextMenu> menus = [];
    private int added;

    private readonly List<MountedLocation> mounts =
    [
        Mount(Root, "Projects"),
        Mount("r2", "Photos", MountStatus.NeedsPermission),
        Mount("r3", "Old drive", kind: MountKind.Snapshot),
    ];

    private readonly List<Bookmark> bookmarks =
    [
        new() { Id = "b1", Name = "Docs", RootId = Root, Path = "docs", Pinned = true, Order = 0 },
        new() { Id = "b2", Name = "<img src=x onerror=alert(1)>", RootId = Root, Path = "src", Category = "Code" },
        new() { Id = "b3", Name = "All PDFs", Type = BookmarkType.Search, Query = "ext:pdf" },
        new() { Id = "b4", Name = "Gone", RootId = "removed", Path = "x" },
    ];

    private SidebarModel Model(bool showHidden = true)
    {
        var model = new SidebarModel();
        model.SetExpanded(SidebarModel.MountKey(Root), true);
        model.SetExpanded("s:recent", true);
        model.SetChildren(SidebarModel.MountKey(Root), ["docs", "src", ".git"]);
        var recent = new List<HistoryItem> { new() { RootId = Root, Path = "src/Pages", IsDirectory = true }, new() { RootId = "removed", Path = "y" } };
        model.Build(mounts, bookmarks, recent, id => mounts.FirstOrDefault(m => m.Id == id)?.DisplayName ?? id, showHidden);
        return model;
    }

    private IRenderedComponent<Sidebar> RenderSidebar(SidebarModel model, bool isMac = false, long key = 1) =>
        Render<Sidebar>(p => p
            .Add(x => x.Model, model)
            .Add(x => x.IsMac, isMac)
            .Add(x => x.RenderKey, key)
            .Add(x => x.OnNodeClick, (Sidebar.NodeClick c) => clicks.Add(c))
            .Add(x => x.OnNodeContextMenu, (Sidebar.NodeContextMenu m) => menus.Add(m))
            .Add(x => x.OnAddLocation, () => added++));

    private static AngleSharp.Dom.IElement Node(IRenderedComponent<Sidebar> cut, string label) =>
        cut.FindAll(".sx-node").Single(n => n.QuerySelector(".sx-node-label")!.TextContent == label);

    [Fact]
    public void Renders_sections_in_order()
    {
        var cut = RenderSidebar(Model());
        var sections = cut.FindAll(".sx-node-section .sx-node-label").Select(n => n.TextContent).ToList();
        Assert.Equal(["Pinned", "Favorites", "Saved searches", "Smart locations", "Locations", "Recent"], sections);
        Assert.Equal("tree", cut.Find(".sx-tree").GetAttribute("role"));
    }

    [Fact]
    public void Renders_locations_with_status()
    {
        var cut = RenderSidebar(Model());
        var projects = Node(cut, "Projects");
        Assert.Contains("sx-node-mount", projects.ClassList);
        Assert.Equal("true", projects.GetAttribute("aria-expanded"));
        Assert.Equal("Projects — Connected (read-only)", projects.GetAttribute("title"));

        var photos = Node(cut, "Photos");
        Assert.Contains("sx-warn", photos.ClassList);
        Assert.Null(photos.GetAttribute("aria-expanded"));
        var badge = photos.QuerySelector(".sx-badge")!;
        Assert.Equal("Reconnect", badge.TextContent.Trim());
        Assert.Contains("sx-badge-action", badge.ClassList);
        Assert.NotNull(photos.QuerySelector(".sx-node-warn"));

        Assert.Equal("Snapshot", Node(cut, "Old drive").QuerySelector(".sx-badge")!.TextContent.Trim());
    }

    [Fact]
    public void Expanded_location_lists_its_folders_at_the_next_level()
    {
        var cut = RenderSidebar(Model());
        var docs = Node(cut, "docs");
        Assert.Contains("sx-node-folder", docs.ClassList);
        Assert.Equal("3", docs.GetAttribute("aria-level"));
        Assert.Equal("false", docs.GetAttribute("aria-expanded"));
        Assert.Equal("--depth:2", docs.GetAttribute("style"));
        Assert.NotEmpty(cut.FindAll(".sx-node-folder").Where(n => n.TextContent.Contains(".git")));
    }

    [Fact]
    public void Hidden_folders_are_left_out_when_hidden_files_are_off()
    {
        var cut = RenderSidebar(Model(showHidden: false));
        Assert.DoesNotContain(".git", cut.FindAll(".sx-node-folder .sx-node-label").Select(n => n.TextContent));
    }

    [Fact]
    public void Folders_not_read_yet_show_a_placeholder_that_is_not_a_tree_item()
    {
        var model = new SidebarModel();
        model.SetExpanded(SidebarModel.MountKey(Root), true);
        model.Build(mounts, [], [], id => id, true);
        var cut = RenderSidebar(model);
        var placeholder = Node(cut, "Loading…");
        Assert.Equal("none", placeholder.GetAttribute("role"));
        Assert.Contains("sx-muted", placeholder.ClassList);
    }

    [Fact]
    public void Renders_bookmarks_saved_searches_and_categories()
    {
        var cut = RenderSidebar(Model());
        var docs = Node(cut, "Docs");
        Assert.Contains("sx-node-bookmark", docs.ClassList);
        Assert.Equal("Projects/docs", docs.GetAttribute("title"));
        Assert.Contains("sx-node-category", Node(cut, "Code").ClassList);
        var search = Node(cut, "All PDFs");
        Assert.Contains("sx-node-savedsearch", search.ClassList);
        Assert.Equal("Saved search: ext:pdf", search.GetAttribute("title"));
    }

    [Fact]
    public void Bookmark_to_a_removed_location_is_flagged()
    {
        var cut = RenderSidebar(Model());
        var gone = Node(cut, "Gone");
        Assert.Contains("sx-warn", gone.ClassList);
        Assert.Contains("location removed", gone.GetAttribute("title"));
    }

    [Fact]
    public void Recent_folders_only_include_mounted_locations()
    {
        var cut = RenderSidebar(Model());
        var recent = cut.FindAll(".sx-node-recent .sx-node-label").Select(n => n.TextContent).ToList();
        Assert.Equal(["Pages"], recent);
    }

    [Fact]
    public void Pinned_bookmarks_show_their_shortcut_per_platform()
    {
        Assert.Equal("Alt+1", Node(RenderSidebar(Model()), "Docs").QuerySelector(".sx-badge")!.TextContent.Trim());
        Assert.Equal("⌃1", Node(RenderSidebar(Model(), isMac: true), "Docs").QuerySelector(".sx-badge")!.TextContent.Trim());
    }

    [Fact]
    public void Bookmark_names_render_as_text()
    {
        var cut = RenderSidebar(Model());
        Assert.Contains("<img src=x onerror=alert(1)>", cut.FindAll(".sx-node-label").Select(n => n.TextContent));
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void Active_folder_and_cursor_are_marked()
    {
        var model = Model();
        model.ActiveKey = SidebarModel.FolderKey(Root, "src");
        model.CursorKey = SidebarModel.MountKey(Root);
        var cut = RenderSidebar(model);
        var src = Node(cut, "src");
        Assert.Contains("sx-current", src.ClassList);
        Assert.DoesNotContain("sx-cursor", src.ClassList);
        var projects = Node(cut, "Projects");
        Assert.Contains("sx-cursor", projects.ClassList);
        Assert.Equal("true", projects.GetAttribute("aria-selected"));
        Assert.Equal(projects.Id, cut.Find(".sx-tree").GetAttribute("aria-activedescendant"));
        Assert.Single(cut.FindAll("[aria-selected=true]"));
        Assert.Single(cut.FindAll(".sx-current"));
    }

    [Fact]
    public void Clicking_a_node_reports_it()
    {
        var cut = RenderSidebar(Model());
        Node(cut, "Docs").Click(new MouseEventArgs { Detail = 2 });
        var click = Assert.Single(clicks);
        Assert.Equal("b:b1", click.Node.Key);
        Assert.Equal(2, click.Detail);
        Assert.False(click.Twisty);
    }

    [Fact]
    public void Clicking_the_twisty_toggles_without_opening()
    {
        var cut = RenderSidebar(Model());
        Node(cut, "Projects").QuerySelector(".sx-twisty")!.Click();
        var click = Assert.Single(clicks);
        Assert.True(click.Twisty);
        Assert.Equal(SidebarModel.MountKey(Root), click.Node.Key);
    }

    [Fact]
    public void Right_click_reports_the_node_and_position()
    {
        var cut = RenderSidebar(Model());
        Node(cut, "Photos").ContextMenu(new MouseEventArgs { ClientX = 5, ClientY = 7 });
        var menu = Assert.Single(menus);
        Assert.Equal("Photos", menu.Node.Label);
        Assert.Equal((5d, 7d), (menu.X, menu.Y));
    }

    [Fact]
    public void Add_folder_button_requests_a_new_read_only_location()
    {
        var cut = RenderSidebar(Model());
        var button = cut.Find(".sx-sidebar-actions button");
        Assert.Contains("read-only", button.GetAttribute("title"));
        button.Click();
        Assert.Equal(1, added);
    }

    [Fact]
    public void Re_renders_only_when_render_key_changes()
    {
        var model = Model();
        var cut = RenderSidebar(model, key: 1);
        cut.Render(p => p.Add(x => x.RenderKey, 2L));
        model.CursorKey = "b:b1";
        cut.Render(p => p.Add(x => x.RenderKey, 2L));
        Assert.DoesNotContain("sx-cursor", Node(cut, "Docs").ClassList);
        cut.Render(p => p.Add(x => x.RenderKey, 3L));
        Assert.Contains("sx-cursor", Node(cut, "Docs").ClassList);
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        var cut = RenderSidebar(Model());
        AssertNoFileWriteActions(cut);
    }
}
