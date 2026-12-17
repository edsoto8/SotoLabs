using SotoLabs.Explorer.Models;

namespace SotoLabs.Tests.Explorer.Core;

public class NavigationHistoryTests
{
    private static HistoryEntry At(string path, string? selected = null, double scroll = 0, string root = "r") =>
        new(PaneLocation.Folder(root, path), selected, scroll);

    [Fact]
    public void New_history_cannot_go_anywhere()
    {
        var h = new NavigationHistory();
        Assert.False(h.CanGoBack);
        Assert.False(h.CanGoForward);
        Assert.Null(h.Back(At("x")));
        Assert.Null(h.Forward(At("x")));
    }

    [Fact]
    public void Back_and_forward_walk_the_stacks_and_restore_selection_and_scroll()
    {
        var h = new NavigationHistory();
        h.Push(At("a", "a1", 10));
        h.Push(At("b", "b1", 20));
        // Currently at "c".
        var back = h.Back(At("c", "c1", 30))!;
        Assert.Equal(At("b", "b1", 20), back);
        Assert.True(h.CanGoForward);
        back = h.Back(back)!;
        Assert.Equal(At("a", "a1", 10), back);
        Assert.False(h.CanGoBack);

        var forward = h.Forward(back)!;
        Assert.Equal(At("b", "b1", 20), forward);
        forward = h.Forward(forward)!;
        Assert.Equal(At("c", "c1", 30), forward);
        Assert.False(h.CanGoForward);
        Assert.Equal(2, h.BackEntries.Count);
    }

    [Fact]
    public void New_navigation_truncates_forward_history()
    {
        var h = new NavigationHistory();
        h.Push(At("a"));
        h.Push(At("b"));
        h.Back(At("c"));
        Assert.True(h.CanGoForward);
        h.Push(At("b"));
        Assert.False(h.CanGoForward);
        Assert.Empty(h.ForwardEntries);
    }

    [Fact]
    public void Leaving_the_start_view_is_not_recorded()
    {
        var h = new NavigationHistory();
        h.Push(new HistoryEntry(PaneLocation.None, null, 0));
        Assert.False(h.CanGoBack);

        h.Push(At("a"));
        h.Back(new HistoryEntry(PaneLocation.None, null, 0));
        Assert.False(h.CanGoForward);
    }

    [Fact]
    public void History_is_bounded_and_drops_the_oldest()
    {
        var h = new NavigationHistory();
        for (var i = 0; i < NavigationHistory.MaxEntries + 10; i++) h.Push(At("p" + i));
        Assert.Equal(NavigationHistory.MaxEntries, h.BackEntries.Count);
        Assert.Equal("p10", h.BackEntries[0].Location.Path);
        Assert.Equal("p59", h.BackEntries[^1].Location.Path);
    }

    [Fact]
    public void Load_keeps_the_most_recent_entries_and_Clone_is_independent()
    {
        var h = new NavigationHistory();
        h.Load(Enumerable.Range(0, 70).Select(i => At("b" + i)), [At("f")]);
        Assert.Equal(NavigationHistory.MaxEntries, h.BackEntries.Count);
        Assert.Equal("b20", h.BackEntries[0].Location.Path);
        Assert.Single(h.ForwardEntries);

        var copy = h.Clone();
        copy.Push(At("new"));
        Assert.Single(h.ForwardEntries);
        Assert.Empty(copy.ForwardEntries);
        Assert.Equal(NavigationHistory.MaxEntries, h.BackEntries.Count);
        Assert.Equal("b69", h.BackEntries[^1].Location.Path);
    }

    [Fact]
    public void RemoveRoot_drops_folder_entries_of_that_root_but_keeps_searches()
    {
        var h = new NavigationHistory();
        h.Load(
            [At("a", root: "gone"), new HistoryEntry(PaneLocation.Search("q", SearchScope.Subtree, "gone", "a"), null, 0), At("b", root: "kept")],
            [At("c", root: "gone"), At("d", root: "kept")]);
        h.RemoveRoot("gone");
        Assert.Equal(2, h.BackEntries.Count);
        Assert.True(h.BackEntries[0].Location.IsSearch);
        Assert.Equal("kept", h.BackEntries[1].Location.RootId);
        Assert.Equal("d", Assert.Single(h.ForwardEntries).Location.Path);
    }

    [Fact]
    public void PaneLocation_equality_is_by_value()
    {
        Assert.Equal(PaneLocation.Folder("r", "a"), PaneLocation.Folder("r", "a"));
        Assert.NotEqual(PaneLocation.Folder("r", "a"), PaneLocation.Folder("r", "A"));
        Assert.NotEqual(PaneLocation.Folder("r", "a"), PaneLocation.Folder("s", "a"));
        Assert.Equal(PaneLocation.None, new PaneLocation());
        Assert.True(PaneLocation.None.IsEmpty);
        Assert.False(PaneLocation.Folder("r", "").IsEmpty);
    }

    [Fact]
    public void Search_locations_compare_query_scope_base_title_and_content()
    {
        var a = PaneLocation.Search("invoice", SearchScope.Subtree, "r", "docs");
        Assert.Equal(a, PaneLocation.Search("invoice", SearchScope.Subtree, "r", "docs"));
        Assert.True(a.IsSearch);
        Assert.False(a.IsEmpty);
        Assert.NotEqual(a, PaneLocation.Search("Invoice", SearchScope.Subtree, "r", "docs"));
        Assert.NotEqual(a, PaneLocation.Search("invoice", SearchScope.AllLocations, "r", "docs"));
        Assert.NotEqual(a, PaneLocation.Search("invoice", SearchScope.Subtree, "r", ""));
        Assert.NotEqual(a, a with { Title = "Saved" });
        Assert.NotEqual(a, a with { Content = true });
        Assert.NotEqual(a, PaneLocation.Folder("r", "docs"));
        // An empty query is still a search, not the start view.
        Assert.True(PaneLocation.Search("", SearchScope.AllLocations).IsSearch);
        Assert.False(PaneLocation.Search("", SearchScope.AllLocations).IsEmpty);
    }

    [Fact]
    public void Each_pane_has_its_own_history()
    {
        var tab1 = new ExplorerTab();
        var tab2 = new ExplorerTab();
        tab1.ActivePane.History.Push(At("a"));
        Assert.True(tab1.ActivePane.History.CanGoBack);
        Assert.False(tab2.ActivePane.History.CanGoBack);
        tab1.Panes.Add(new PaneState());
        Assert.True(tab1.DualPane);
        Assert.False(tab1.Panes[1].History.CanGoBack);
    }
}
