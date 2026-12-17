using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class FileViewTests : ExplorerComponentTestContext
{
    // 2024-03-14 09:26:00 UTC
    private const long Modified = 1710408360000;

    private readonly ExplorerSettings settings = new();

    private static PaneState Pane(IEnumerable<FileEntry> entries, bool showHidden = true, ViewMode mode = ViewMode.Details)
    {
        var pane = new PaneState { Location = PaneLocation.Folder(Root, "docs"), ViewMode = mode };
        pane.SetItems(entries, showHidden);
        return pane;
    }

    private IRenderedComponent<FileView> RenderView(PaneState pane, Action<ComponentParameterCollectionBuilder<FileView>>? extra = null) =>
        Render<FileView>(p =>
        {
            p.Add(x => x.Pane, pane).Add(x => x.Settings, settings).Add(x => x.RenderKey, 1L);
            extra?.Invoke(p);
        });

    /// <summary>An entry whose name is used verbatim (it may contain characters a path would split on).</summary>
    private static FileEntry Named(string name, long? size = null) => new(Root, "docs", name, false) { Size = size, ModifiedMs = Modified };

    private static List<string> Names(IRenderedComponent<FileView> cut) =>
        cut.FindAll(".sx-row .sx-name").Select(n => n.TextContent).ToList();

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<FileView> cut, string name) =>
        cut.FindAll(".sx-row").Single(r => r.QuerySelector(".sx-name")!.TextContent == name);

    private static string Cell(AngleSharp.Dom.IElement row, string column) => row.QuerySelector(".sx-c-" + column)!.TextContent;

    [Fact]
    public void Renders_one_row_per_entry_with_a_listbox_role()
    {
        var cut = RenderView(Pane([File("docs/a.txt", 10, Modified), File("docs/b.md", 20, Modified), Folder("docs/sub")]));
        Assert.Equal(3, cut.FindAll(".sx-row[role=option]").Count);
        var list = cut.Find(".sx-list");
        Assert.Equal("listbox", list.GetAttribute("role"));
        Assert.Equal("true", list.GetAttribute("aria-multiselectable"));
    }

    [Fact]
    public void Shows_real_size_date_and_type()
    {
        var cut = RenderView(Pane([File("docs/report.pdf", 2048, Modified)]));
        var row = Row(cut, "report.pdf");
        Assert.Equal("2.00 KB", Cell(row, "size"));
        Assert.Equal(Format.Date(Modified), Cell(row, "modified"));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", Cell(row, "modified"));
        Assert.Equal("PDF document", Cell(row, "type"));
    }

    [Fact]
    public void Unknown_metadata_is_blank_never_invented()
    {
        var unread = File("docs/unread.txt");
        var failed = File("docs/vanished.txt");
        failed.MetadataError = true;
        var cut = RenderView(Pane([unread, failed, Folder("docs/sub")]));

        Assert.Equal("", Cell(Row(cut, "unread.txt"), "size"));
        Assert.Equal("", Cell(Row(cut, "unread.txt"), "modified"));
        Assert.Equal("—", Cell(Row(cut, "vanished.txt"), "size"));
        Assert.Equal("", Cell(Row(cut, "vanished.txt"), "modified"));
        // Folders never get a size or a date the browser didn't report.
        Assert.Equal("", Cell(Row(cut, "sub"), "size"));
        Assert.Equal("", Cell(Row(cut, "sub"), "modified"));
        Assert.Equal("Folder", Cell(Row(cut, "sub"), "type"));
        Assert.DoesNotContain("0 bytes", cut.Markup);
        Assert.DoesNotContain("1970", cut.Markup);
    }

    [Fact]
    public void Zero_byte_file_shows_its_real_size()
    {
        var cut = RenderView(Pane([File("docs/empty.txt", 0, Modified)]));
        Assert.Equal("0 bytes", Cell(Row(cut, "empty.txt"), "size"));
    }

    [Fact]
    public void Default_columns_are_name_modified_type_size()
    {
        var cut = RenderView(Pane([File("docs/a.txt", 1, Modified)]));
        var headers = cut.FindAll(".sx-hbtn").Select(b => b.ChildNodes.First().TextContent.Trim()).ToList();
        Assert.Equal(["Name", "Modified", "Type", "Size"], headers);
        Assert.Empty(cut.FindAll(".sx-row .sx-c-extension"));
        Assert.Empty(cut.FindAll(".sx-row .sx-c-location"));
    }

    [Fact]
    public void Hidden_columns_are_not_rendered_and_visible_ones_are()
    {
        settings.Columns.Single(c => c.Column == ListColumn.Extension).Visible = true;
        settings.Columns.Single(c => c.Column == ListColumn.Size).Visible = false;
        var cut = RenderView(Pane([File("docs/a.TXT", 1, Modified)]));
        var headers = cut.FindAll(".sx-hbtn").Select(b => b.ChildNodes.First().TextContent.Trim()).ToList();
        Assert.Equal(["Name", "Modified", "Type", "Ext"], headers);
        Assert.Equal("txt", Cell(cut.Find(".sx-row"), "extension"));
        Assert.Empty(cut.FindAll(".sx-row .sx-c-size"));
        Assert.Contains("--sx-col-Extension:70px", cut.Find(".sx-list").GetAttribute("style"));
    }

    [Fact]
    public void Location_column_appears_for_search_results()
    {
        var cut = RenderView(Pane([File("docs/deep/a.txt", 1, Modified)]), p => p
            .Add(x => x.ShowLocation, true)
            .Add(x => x.LocationText, e => "Projects/" + e.ParentPath));
        Assert.Contains("Location", cut.FindAll(".sx-hbtn").Select(b => b.ChildNodes.First().TextContent.Trim()));
        Assert.Equal("Projects/docs/deep", Cell(cut.Find(".sx-row"), "location"));
    }

    [Fact]
    public void Sort_indicator_marks_only_the_sorted_column()
    {
        var pane = Pane([File("docs/a.txt", 1, Modified), File("docs/b.txt", 2, Modified)]);
        pane.SetSort(new SortSpec(SortColumn.Size, true), showHidden: true);
        var cut = RenderView(pane);
        var indicator = Assert.Single(cut.FindAll(".sx-sort"));
        Assert.Equal("▾", indicator.TextContent);
        Assert.Equal("true", indicator.GetAttribute("aria-hidden"));
        Assert.Contains("Size", indicator.ParentElement!.TextContent);
        Assert.Equal(["b.txt", "a.txt"], Names(cut));

        pane.SetSort(new SortSpec(SortColumn.Name, false), showHidden: true);
        cut.Render(p => p.Add(x => x.RenderKey, 2L));
        indicator = Assert.Single(cut.FindAll(".sx-sort"));
        Assert.Equal("▴", indicator.TextContent);
        Assert.Contains("Name", indicator.ParentElement!.TextContent);
    }

    [Fact]
    public void Clicking_a_header_requests_that_sort()
    {
        SortColumn? requested = null;
        var cut = RenderView(Pane([File("docs/a.txt")]), p => p.Add(x => x.OnSort, (SortColumn c) => requested = c));
        cut.FindAll(".sx-hbtn").Single(b => b.TextContent.Trim() == "Modified").Click();
        Assert.Equal(SortColumn.Modified, requested);
    }

    [Fact]
    public void Folders_come_first_in_natural_order()
    {
        var cut = RenderView(Pane([
            File("docs/file10.txt"), File("docs/file2.txt"), File("docs/File1.txt"), Folder("docs/zeta"), Folder("docs/Alpha"), File("docs/a.txt"),
        ]));
        Assert.Equal(["Alpha", "zeta", "a.txt", "File1.txt", "file2.txt", "file10.txt"], Names(cut));
    }

    [Fact]
    public void Cursor_row_is_selected_when_nothing_else_is()
    {
        var pane = Pane([File("docs/a.txt"), File("docs/b.txt"), File("docs/c.txt")]);
        pane.MoveTo(1, extend: false);
        var cut = RenderView(pane, p => p.Add(x => x.PaneIndex, 0));
        var rows = cut.FindAll(".sx-row");
        Assert.Equal(["false", "true", "false"], rows.Select(r => r.GetAttribute("aria-selected")));
        Assert.Contains("sx-selected", rows[1].ClassList);
        Assert.Contains("sx-cursor", rows[1].ClassList);
        Assert.DoesNotContain("sx-selected", rows[0].ClassList);
        Assert.Equal(rows[1].Id, cut.Find(".sx-list").GetAttribute("aria-activedescendant"));
        Assert.Equal("sx-r0-1", rows[1].Id);
    }

    [Fact]
    public void Multi_selection_marks_every_selected_row()
    {
        var pane = Pane([File("docs/a.txt"), File("docs/b.txt"), File("docs/c.txt")]);
        pane.MoveTo(0, extend: false);
        pane.Toggle(2);
        var cut = RenderView(pane);
        var rows = cut.FindAll(".sx-row");
        Assert.Equal(["true", "false", "true"], rows.Select(r => r.GetAttribute("aria-selected")));
        Assert.Contains("sx-cursor", rows[2].ClassList);
        Assert.DoesNotContain("sx-cursor", rows[0].ClassList);
        Assert.Contains("sx-selected", rows[0].ClassList);
    }

    [Fact]
    public void Re_renders_only_when_render_key_changes()
    {
        var pane = Pane([File("docs/a.txt"), File("docs/b.txt")]);
        pane.MoveTo(0, extend: false);
        var cut = RenderView(pane);
        cut.Render(p => p.Add(x => x.RenderKey, 2L));
        pane.MoveTo(1, extend: false);
        cut.Render(p => p.Add(x => x.RenderKey, 2L));
        Assert.Equal("true", cut.FindAll(".sx-row")[0].GetAttribute("aria-selected"));
        cut.Render(p => p.Add(x => x.RenderKey, 3L));
        Assert.Equal("true", cut.FindAll(".sx-row")[1].GetAttribute("aria-selected"));
    }

    [Fact]
    public void Hidden_entries_are_styled_or_left_out()
    {
        var entries = new[] { File("docs/.env"), File("docs/visible.txt"), Folder("docs/.git") };
        var cut = RenderView(Pane(entries, showHidden: true));
        Assert.Contains("sx-hidden-entry", Row(cut, ".env").ClassList);
        Assert.Contains("sx-hidden-entry", Row(cut, ".git").ClassList);
        Assert.DoesNotContain("sx-hidden-entry", Row(cut, "visible.txt").ClassList);

        var hidden = RenderView(Pane(entries, showHidden: false));
        Assert.Equal(["visible.txt"], Names(hidden));
    }

    [Fact]
    public void Empty_folder_shows_the_empty_text()
    {
        var cut = RenderView(Pane([]));
        Assert.Equal("This folder is empty.", cut.Find(".sx-empty").TextContent);
        Assert.Empty(cut.FindAll(".sx-row"));
        Assert.Null(cut.Find(".sx-list").GetAttribute("aria-activedescendant"));

        var custom = RenderView(Pane([]), p => p.Add(x => x.EmptyText, "No results — search complete."));
        Assert.Equal("No results — search complete.", custom.Find(".sx-empty").TextContent);
    }

    [Theory]
    [InlineData("<img src=x onerror=alert(1)>.txt")]
    [InlineData("\"quote'.md")]
    [InlineData("<script>alert('x')<script>.js")]
    [InlineData("a&amp;b <b>bold<b>.html")]
    [InlineData("invoice\u202Etxt.exe")]
    [InlineData("{{7*7}} @(1+1) ${x}.cs")]
    public void Malicious_file_names_render_as_text(string name)
    {
        var cut = RenderView(Pane([Named(name, 5)]), p => p.Add(x => x.ShowLocation, true));
        var row = cut.Find(".sx-row");
        // Text-direction controls are shown as U+FFFD so they cannot reorder what the user sees.
        Assert.Equal(Format.Visible(name), row.QuerySelector(".sx-name")!.TextContent);
        Assert.Empty(cut.FindAll("img"));
        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(cut.FindAll(".sx-row b"));
        Assert.Empty(cut.FindAll("[onerror]"));
        // The name is only text inside its span: no element children besides what the view adds.
        Assert.Empty(row.QuerySelector(".sx-name")!.Children);
    }

    [Fact]
    public void Right_to_left_override_cannot_disguise_the_real_type()
    {
        // Displayed by a browser as "invoiceexe.txt", but it is an .exe and the Type column says so.
        var entry = Named("invoice\u202Etxt.exe", 5);
        var cut = RenderView(Pane([entry]));
        var row = cut.Find(".sx-row");
        Assert.Equal("exe", entry.Extension);
        Assert.Equal(FileKinds.Describe(entry), Cell(row, "type"));
        Assert.NotEqual("Text document", Cell(row, "type"));
        // The override character itself is made visible, so the name reads "invoice\uFFFDtxt.exe".
        var shown = row.QuerySelector(".sx-name")!.TextContent;
        Assert.DoesNotContain('\u202E', shown);
        Assert.Equal("invoice\uFFFDtxt.exe", shown);
    }

    [Theory]
    [InlineData("plain.txt", "plain.txt")]
    [InlineData("a\u202Eb\u2066c\u200Fd", "a\uFFFDb\uFFFDc\uFFFDd")]
    [InlineData("", "")]
    public void Visible_replaces_bidi_controls_and_keeps_length(string input, string expected)
    {
        Assert.Equal(expected, Format.Visible(input));
        Assert.Equal(input.Length, Format.Visible(input).Length);
    }

    [Fact]
    public void Search_highlights_render_marks_around_matches_only()
    {
        var pane = Pane([Named("<b>report.txt"), File("docs/other.md")]);
        pane.SetFilter("report", showHidden: true);
        var cut = RenderView(pane);
        var name = Assert.Single(cut.FindAll(".sx-row .sx-name"));
        Assert.Equal("<b>report.txt", name.TextContent);
        Assert.NotEmpty(name.QuerySelectorAll("mark"));
        Assert.All(name.QuerySelectorAll("mark"), m => Assert.Contains(m.TextContent, "report"));
        Assert.Empty(name.QuerySelectorAll("b"));
    }

    [Fact]
    public void Row_events_report_index_and_modifiers()
    {
        FileView.RowClick? click = null;
        int? opened = null;
        FileView.RowContextMenu? menu = null;
        var cut = RenderView(Pane([File("docs/a.txt"), File("docs/b.txt")]), p => p
            .Add(x => x.OnRowClick, (FileView.RowClick c) => click = c)
            .Add(x => x.OnRowOpen, (int i) => opened = i)
            .Add(x => x.OnRowContextMenu, (FileView.RowContextMenu m) => menu = m));
        var row = cut.FindAll(".sx-row")[1];
        row.Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { CtrlKey = true, Detail = 1 });
        Assert.Equal(new FileView.RowClick(1, true, false, 1), click);
        cut.FindAll(".sx-row")[0].Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { ShiftKey = true });
        Assert.Equal(new FileView.RowClick(0, false, true, 0), click);
        cut.FindAll(".sx-row")[1].DoubleClick();
        Assert.Equal(1, opened);
        cut.FindAll(".sx-row")[0].ContextMenu(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { ClientX = 10, ClientY = 20 });
        Assert.Equal(new FileView.RowContextMenu(0, 10, 20), menu);
    }

    [Fact]
    public void List_mode_shows_names_without_columns()
    {
        var cut = RenderView(Pane([File("docs/a.txt", 1, Modified), Folder("docs/sub")], mode: ViewMode.List));
        Assert.Empty(cut.FindAll(".sx-header"));
        Assert.Equal(["sub", "a.txt"], Names(cut));
        Assert.Empty(cut.FindAll(".sx-c-size"));
        Assert.Contains("sx-mode-list", cut.Find(".sx-list").ClassList);
    }

    [Fact]
    public void Grid_mode_shows_tiles_with_thumbnails_only_for_images()
    {
        Fs.AddFile(Root, "docs/photo.png", "", size: 100);
        var cut = RenderView(Pane([File("docs/photo.png", 100), File("docs/notes.txt", 5)], mode: ViewMode.Grid));
        var tiles = cut.FindAll(".sx-tile");
        Assert.Equal(2, tiles.Count);
        Assert.Equal(["notes.txt", "photo.png"], tiles.Select(t => t.QuerySelector(".sx-tile-name")!.TextContent));
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll("img.sx-thumb")));
        Assert.Equal("", cut.Find("img.sx-thumb").GetAttribute("alt"));
        Assert.Equal("photo.png", cut.Find("img.sx-thumb").Closest(".sx-tile")!.GetAttribute("title"));
    }

    [Fact]
    public void Columns_view_mode_falls_back_to_details()
    {
        var cut = RenderView(Pane([File("docs/a.txt")], mode: ViewMode.Columns));
        Assert.Equal(ViewMode.Details, cut.Instance.Mode);
        Assert.NotEmpty(cut.FindAll(".sx-header"));
    }

    [Fact]
    public async Task Disposing_releases_thumbnail_urls()
    {
        var pane = Pane([File("docs/a.png")], mode: ViewMode.Grid);
        var cut = RenderView(pane);
        await cut.Instance.DisposeAsync();
        Assert.Contains($"thumbs-{pane.Id}", Fs.ReleasedOwners);
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        var cut = RenderView(Pane([File("docs/a.txt", 1, Modified), Folder("docs/sub")]));
        AssertNoFileWriteActions(cut);
    }
}
