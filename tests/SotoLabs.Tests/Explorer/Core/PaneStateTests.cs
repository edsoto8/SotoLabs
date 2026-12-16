using SotoLabs.Explorer.Models;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class PaneStateTests
{
    private static string[] Names(IEnumerable<FileEntry> entries) => entries.Select(e => e.Name).ToArray();

    [Fact]
    public void New_items_put_the_cursor_on_the_first_item_with_nothing_selected()
    {
        var pane = PaneWith();
        Assert.Equal(5, pane.View.Count);
        Assert.Equal(5, pane.SourceCount);
        Assert.Equal(0, pane.Cursor);
        Assert.Equal(0, pane.Anchor);
        Assert.Equal("a.txt", pane.Current!.Name);
        Assert.Equal(0, pane.SelectedCount);
        // The focused item counts as the selection when nothing is explicitly selected.
        Assert.Equal(["a.txt"], Names(pane.SelectedEntries));
    }

    [Fact]
    public void Empty_pane_has_no_cursor_and_no_selection()
    {
        var pane = new PaneState();
        pane.SetItems([], showHidden: true);
        Assert.Equal(-1, pane.Cursor);
        Assert.Null(pane.Current);
        Assert.Empty(pane.SelectedEntries);
        pane.MoveTo(3, extend: true);
        Assert.Equal(-1, pane.Cursor);
        pane.MoveBy(1, extend: false);
        Assert.Equal(-1, pane.Cursor);
        pane.SelectAll();
        Assert.Equal(0, pane.SelectedCount);
        Assert.False(pane.TypeAhead("a", restart: false));
        pane.Toggle(0);
        Assert.Equal(0, pane.SelectedCount);
    }

    [Fact]
    public void MoveTo_single_selects_by_cursor_and_clamps()
    {
        var pane = PaneWith();
        pane.MoveTo(2, extend: false);
        Assert.Equal("c.txt", pane.Current!.Name);
        Assert.Equal(0, pane.SelectedCount);
        pane.MoveTo(99, extend: false);
        Assert.Equal(4, pane.Cursor);
        pane.MoveTo(-5, extend: false);
        Assert.Equal(0, pane.Cursor);
    }

    [Fact]
    public void MoveBy_steps_and_stops_at_the_edges()
    {
        var pane = PaneWith();
        pane.MoveBy(1, extend: false);
        Assert.Equal(1, pane.Cursor);
        pane.MoveBy(-1, extend: false);
        pane.MoveBy(-1, extend: false);
        Assert.Equal(0, pane.Cursor);
        pane.MoveBy(100, extend: false);
        Assert.Equal(4, pane.Cursor);
    }

    [Fact]
    public void Shift_range_selects_from_the_anchor_in_both_directions()
    {
        var pane = PaneWith();
        pane.MoveTo(2, extend: false);
        pane.MoveTo(4, extend: true);
        Assert.Equal(["c.txt", "d.txt", "e.txt"], Names(pane.SelectedEntries));
        Assert.Equal(2, pane.Anchor);
        // Reversing past the anchor shrinks then grows the other way.
        pane.MoveTo(0, extend: true);
        Assert.Equal(["a.txt", "b.txt", "c.txt"], Names(pane.SelectedEntries));
        Assert.Equal(0, pane.Cursor);
        Assert.Equal(2, pane.Anchor);
        pane.MoveBy(1, extend: true);
        Assert.Equal(["b.txt", "c.txt"], Names(pane.SelectedEntries));
    }

    [Fact]
    public void Plain_move_after_a_range_clears_the_selection()
    {
        var pane = PaneWith();
        pane.MoveTo(3, extend: true);
        Assert.Equal(4, pane.SelectedCount);
        pane.MoveTo(1, extend: false);
        Assert.Equal(0, pane.SelectedCount);
        Assert.Equal(1, pane.Anchor);
    }

    [Fact]
    public void Toggle_adds_the_implicit_cursor_item_then_toggles_individually()
    {
        var pane = PaneWith();
        pane.Toggle(2);
        Assert.Equal(["a.txt", "c.txt"], Names(pane.SelectedEntries));
        Assert.Equal(2, pane.Cursor);
        Assert.Equal(2, pane.Anchor);
        pane.Toggle(4);
        Assert.Equal(["a.txt", "c.txt", "e.txt"], Names(pane.SelectedEntries));
        pane.Toggle(2);
        Assert.Equal(["a.txt", "e.txt"], Names(pane.SelectedEntries));
        Assert.True(pane.IsSelected(pane.View[0]));
        Assert.False(pane.IsSelected(pane.View[2]));
    }

    [Fact]
    public void Toggle_on_the_cursor_item_selects_just_it()
    {
        var pane = PaneWith();
        pane.Toggle(0);
        Assert.Equal(1, pane.SelectedCount);
        pane.Toggle(0);
        Assert.Equal(0, pane.SelectedCount);
    }

    [Fact]
    public void Toggle_out_of_range_changes_nothing()
    {
        var pane = PaneWith();
        var version = pane.Version;
        pane.Toggle(-1);
        pane.Toggle(5);
        Assert.Equal(version, pane.Version);
        Assert.Equal(0, pane.SelectedCount);
    }

    [Fact]
    public void Click_supports_plain_ctrl_and_shift()
    {
        var pane = PaneWith();
        pane.Click(3, toggle: false, range: false);
        Assert.Equal("d.txt", pane.Current!.Name);
        Assert.Equal(0, pane.SelectedCount);

        pane.Click(1, toggle: true, range: false);
        Assert.Equal(["b.txt", "d.txt"], Names(pane.SelectedEntries));

        pane.Click(4, toggle: false, range: true);
        Assert.Equal(["b.txt", "c.txt", "d.txt", "e.txt"], Names(pane.SelectedEntries));

        pane.Click(0, toggle: false, range: false);
        Assert.Equal(0, pane.SelectedCount);
        Assert.Equal(["a.txt"], Names(pane.SelectedEntries));
    }

    [Fact]
    public void SelectAll_and_ClearSelection()
    {
        var pane = PaneWith();
        pane.MoveTo(3, extend: false);
        pane.SelectAll();
        Assert.Equal(5, pane.SelectedCount);
        Assert.Equal(Names(pane.View), Names(pane.SelectedEntries));
        Assert.Equal(3, pane.Cursor);
        pane.ClearSelection();
        Assert.Equal(0, pane.SelectedCount);
        Assert.Equal(3, pane.Anchor);
        Assert.Equal(["d.txt"], Names(pane.SelectedEntries));
    }

    [Fact]
    public void InvertSelection_selects_the_rest_and_keeps_the_cursor()
    {
        var pane = PaneWith();
        pane.MoveTo(0, extend: false);
        pane.MoveTo(1, extend: true); // a, b selected; cursor on b
        pane.InvertSelection();
        Assert.Equal(1, pane.Cursor);
        Assert.Equal(Names(pane.View).Skip(2).ToArray(), Names(pane.SelectedEntries));
        pane.InvertSelection();
        Assert.Equal(Names(pane.View).Take(2).ToArray(), Names(pane.SelectedEntries));
    }

    [Fact]
    public void InvertSelection_treats_the_cursor_item_as_selected_when_nothing_is()
    {
        var pane = PaneWith();
        pane.MoveTo(2, extend: false);
        pane.InvertSelection();
        Assert.Equal(4, pane.SelectedCount);
        Assert.DoesNotContain(pane.View[2].Name, Names(pane.SelectedEntries));
        Assert.Equal(2, pane.Cursor);
    }

    [Fact]
    public void Selection_distinguishes_same_named_entries_in_different_locations()
    {
        var pane = new PaneState();
        var a = File("x.txt", root: "r1");
        var b = File("x.txt", root: "r2");
        pane.SetItems([a, b], showHidden: true);
        pane.MoveTo(pane.IndexOf(a), extend: false);
        pane.Toggle(pane.IndexOf(a));
        Assert.True(pane.IsSelected(a));
        Assert.False(pane.IsSelected(b));
        pane.SelectAll();
        Assert.Equal(2, pane.SelectedCount);
    }

    [Fact]
    public void Hidden_entries_are_excluded_from_the_view_only_when_asked()
    {
        var pane = new PaneState();
        pane.SetItems([File(".env"), File("a.txt"), Dir(".git")], showHidden: false);
        Assert.Equal(["a.txt"], Names(pane.View));
        Assert.Equal(3, pane.SourceCount);
        pane.Rebuild(showHidden: true);
        Assert.Equal(3, pane.View.Count);
    }

    [Fact]
    public void Folders_sort_first_and_sort_can_be_reversed()
    {
        var pane = new PaneState();
        pane.SetItems([File("b.txt"), Dir("z"), File("a.txt"), Dir("y")], showHidden: true);
        Assert.Equal(["y", "z", "a.txt", "b.txt"], Names(pane.View));
        pane.SetSort(new SortSpec(SortColumn.Name, true), showHidden: true);
        Assert.Equal(["z", "y", "b.txt", "a.txt"], Names(pane.View));
        pane.SetSort(new SortSpec(SortColumn.Name, false, FoldersFirst: false), showHidden: true);
        Assert.Equal(["a.txt", "b.txt", "y", "z"], Names(pane.View));
    }

    [Fact]
    public void Sort_keeps_the_cursor_on_the_same_entry()
    {
        var pane = PaneWith();
        pane.MoveTo(1, extend: false);
        pane.SetSort(new SortSpec(SortColumn.Name, true), showHidden: true);
        Assert.Equal("b.txt", pane.Current!.Name);
        Assert.Equal(3, pane.Cursor);
    }

    [Fact]
    public void Filter_limits_the_view_moves_the_cursor_to_the_first_match_and_can_be_cleared()
    {
        var pane = PaneWith("a.txt", "b.md", "c.md", "d.txt");
        pane.MoveTo(3, extend: false);
        pane.SetFilter("ext:md", showHidden: true);
        Assert.Equal("ext:md", pane.FilterText);
        Assert.NotNull(pane.Filter);
        Assert.Equal(["b.md", "c.md"], Names(pane.View));
        Assert.Equal(4, pane.SourceCount);
        Assert.Equal("b.md", pane.Current!.Name);

        pane.SetFilter("  ", showHidden: true);
        Assert.Null(pane.Filter);
        Assert.Equal(4, pane.View.Count);
    }

    [Fact]
    public void Filter_drops_selected_items_that_are_no_longer_visible()
    {
        var pane = PaneWith("a.txt", "b.md", "c.md", "d.txt");
        pane.SelectAll();
        pane.SetFilter("ext:md", showHidden: true);
        // MoveTo(0) after filtering clears the explicit selection; nothing hidden may stay selected.
        Assert.All(pane.SelectedEntries, e => Assert.Equal("md", e.Extension));
        pane.SelectAll();
        Assert.Equal(2, pane.SelectedCount);
    }

    [Fact]
    public void Name_filter_reports_highlight_ranges()
    {
        var pane = PaneWith("alpha.txt", "beta.txt", "gamma.txt");
        pane.SetFilter("beta", showHidden: true, fuzzy: false);
        var entry = Assert.Single(pane.View);
        Assert.Equal("beta.txt", entry.Name);
        Assert.NotNull(pane.HighlightsFor(entry));
        pane.SetFilter("", showHidden: true);
        Assert.Null(pane.HighlightsFor(entry));
    }

    [Fact]
    public void Filter_that_matches_nothing_leaves_an_empty_view()
    {
        var pane = PaneWith();
        pane.SetFilter("ext:zip", showHidden: true);
        Assert.Empty(pane.View);
        Assert.Equal(-1, pane.Cursor);
        Assert.Null(pane.Current);
    }

    [Fact]
    public void SetItems_keeps_focus_and_selection_of_entries_that_still_exist()
    {
        var pane = PaneWith();
        pane.MoveTo(1, extend: false);
        pane.Toggle(3);  // b and d selected, cursor on d
        pane.SetItems(new[] { "b.txt", "d.txt", "f.txt", "a.txt" }.Select(n => File(n)), showHidden: true);
        Assert.Equal("d.txt", pane.Current!.Name);
        Assert.Equal(["b.txt", "d.txt"], Names(pane.SelectedEntries));
    }

    [Fact]
    public void SetItems_with_focus_name_moves_the_cursor_there()
    {
        var pane = PaneWith();
        pane.SetItems(new[] { "a.txt", "b.txt", "c.txt" }.Select(n => File(n)), showHidden: true, focusName: "c.txt");
        Assert.Equal("c.txt", pane.Current!.Name);
    }

    [Fact]
    public void Cursor_is_clamped_when_the_focused_entry_disappears()
    {
        var pane = PaneWith();
        pane.MoveTo(4, extend: false);
        pane.SetItems(new[] { "a.txt", "b.txt" }.Select(n => File(n)), showHidden: true);
        Assert.Equal(1, pane.Cursor);
    }

    [Fact]
    public void FocusName_and_FocusEntry()
    {
        var pane = PaneWith();
        Assert.True(pane.FocusName("d.txt"));
        Assert.Equal(3, pane.Cursor);
        Assert.False(pane.FocusName("missing.txt"));
        Assert.Equal(3, pane.Cursor);
        Assert.True(pane.FocusEntry(File("b.txt")));
        Assert.Equal(1, pane.Cursor);
        Assert.False(pane.FocusEntry(File("b.txt", root: "other")));
    }

    [Fact]
    public void IndexOf_uses_entry_identity_and_tracks_rebuilds()
    {
        var pane = PaneWith();
        var c = pane.View[2];
        Assert.Equal(2, pane.IndexOf(c));
        Assert.Equal(-1, pane.IndexOf(File("c.txt")));
        pane.SetSort(new SortSpec(SortColumn.Name, true), showHidden: true);
        Assert.Equal(2, pane.IndexOf(c));
        Assert.Equal(0, pane.IndexOf(pane.View[0]));
        Assert.Equal(5, pane.ViewCollection.Count);
    }

    [Fact]
    public void TypeAhead_prefers_prefix_then_substring_and_wraps()
    {
        var pane = PaneWith("apple", "banana", "blueberry", "cherry");
        Assert.True(pane.TypeAhead("b", restart: false));
        Assert.Equal("banana", pane.Current!.Name);
        // Same letter again cycles to the next match.
        Assert.True(pane.TypeAhead("b", restart: true));
        Assert.Equal("blueberry", pane.Current!.Name);
        Assert.True(pane.TypeAhead("B", restart: true));
        Assert.Equal("banana", pane.Current!.Name);
        // Growing prefix keeps the current item when it still matches.
        Assert.True(pane.TypeAhead("ban", restart: false));
        Assert.Equal("banana", pane.Current!.Name);
        // Substring fallback.
        Assert.True(pane.TypeAhead("err", restart: false));
        Assert.Equal("blueberry", pane.Current!.Name);
        Assert.False(pane.TypeAhead("zzz", restart: false));
        Assert.Equal("blueberry", pane.Current!.Name);
        Assert.False(pane.TypeAhead("", restart: false));
    }

    [Fact]
    public void Version_changes_on_every_visible_change()
    {
        var pane = PaneWith();
        var v = pane.Version;
        pane.MoveBy(1, extend: false);
        Assert.True(pane.Version > v);
        v = pane.Version;
        pane.SelectAll();
        Assert.True(pane.Version > v);
        v = pane.Version;
        pane.Touch();
        Assert.Equal(v + 1, pane.Version);
    }

    [Fact]
    public void Clear_resets_items_cursor_and_selection()
    {
        var pane = PaneWith();
        pane.SelectAll();
        pane.Clear();
        Assert.Empty(pane.View);
        Assert.Equal(0, pane.SourceCount);
        Assert.Equal(0, pane.SelectedCount);
        Assert.Equal(-1, pane.Cursor);
        Assert.Equal(-1, pane.Anchor);
    }

    [Fact]
    public void Snapshot_records_location_focused_name_and_scroll()
    {
        var pane = PaneWith();
        pane.Location = PaneLocation.Folder("r", "sub");
        pane.ScrollTop = 120;
        pane.MoveTo(2, extend: false);
        var snapshot = pane.Snapshot();
        Assert.Equal(PaneLocation.Folder("r", "sub"), snapshot.Location);
        Assert.Equal("c.txt", snapshot.SelectedName);
        Assert.Equal(120, snapshot.ScrollTop);
    }

    [Fact]
    public void Title_reflects_the_location()
    {
        var pane = new PaneState();
        Assert.Equal("Start", pane.Title);
        pane.Location = PaneLocation.Folder("r", "");
        Assert.Equal("", pane.Title);
        pane.Location = PaneLocation.Folder("r", "a/b");
        Assert.Equal("b", pane.Title);
        pane.Location = PaneLocation.Search("invoice", SearchScope.AllLocations);
        Assert.Equal("Search: invoice", pane.Title);
        pane.Location = PaneLocation.Search("ext:pdf", SearchScope.AllLocations, title: "All PDFs");
        Assert.Equal("All PDFs", pane.Title);
    }

    [Fact]
    public void Malicious_names_are_plain_data_for_selection_and_type_ahead()
    {
        var pane = PaneWith(MaliciousNames);
        Assert.Equal(MaliciousNames.Length, pane.View.Count);
        Assert.True(pane.FocusName("<script>alert(1)<\u2215script>.txt"));
        Assert.True(pane.TypeAhead("<scr", restart: false));
        Assert.Equal("<script>alert(1)<\u2215script>.txt", pane.Current!.Name);
        Assert.True(pane.TypeAhead("evil\u202E", restart: false));
        pane.SelectAll();
        Assert.Equal(MaliciousNames.Order(StringComparer.Ordinal), Names(pane.SelectedEntries).Order(StringComparer.Ordinal));
    }
}
