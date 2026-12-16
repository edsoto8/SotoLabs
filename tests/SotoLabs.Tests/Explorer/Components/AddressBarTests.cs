using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class AddressBarTests : ExplorerComponentTestContext
{
    private readonly List<AddressTarget?> navigated = [];
    private int editEnded;
    private readonly List<MountedLocation> mounts;

    public AddressBarTests()
    {
        Fs.AddDirectory(Root, "src/Pages/Admin")
            .AddDirectory(Root, "src/Pages/Shared")
            .AddDirectory(Root, "src/Pages/.cache")
            .AddFile(Root, "src/Pages/Index.razor", "x")
            .AddDirectory(Root, "src/Program")
            .AddDirectory(Root, "docs")
            .AddRoot("r2")
            .AddDirectory("r2", "2024");
        mounts = [Mount(Root, "Projects"), Mount("r2", "Photos")];
    }

    private IRenderedComponent<AddressBar> RenderBar(PaneLocation location, bool showHidden = true) =>
        Render<AddressBar>(p => p
            .Add(x => x.Location, location)
            .Add(x => x.RootName, location.RootId == "r2" ? "Photos" : "Projects")
            .Add(x => x.Mounts, mounts)
            .Add(x => x.ShowHidden, showHidden)
            .Add(x => x.OnNavigate, (AddressTarget? t) => navigated.Add(t))
            .Add(x => x.OnEditEnded, () => editEnded++));

    private static List<string> Crumbs(IRenderedComponent<AddressBar> cut) =>
        cut.FindAll(".sx-crumb").Select(c => c.TextContent.Trim()).ToList();

    private static List<string> Suggestions(IRenderedComponent<AddressBar> cut) =>
        cut.FindAll("#sx-address-suggestions [role=option] span").Select(s => s.TextContent).ToList();

    private static IRenderedComponent<AddressBar> Edit(IRenderedComponent<AddressBar> cut)
    {
        cut.InvokeAsync(cut.Instance.BeginEditAsync).GetAwaiter().GetResult();
        return cut;
    }

    private static void Key(IRenderedComponent<AddressBar> cut, string key) => cut.Find("input").KeyDown(new KeyboardEventArgs { Key = key });

    [Fact]
    public void Start_view_shows_locations_crumb()
    {
        var cut = RenderBar(PaneLocation.None);
        var crumb = cut.Find(".sx-crumb");
        Assert.Equal("Locations", crumb.TextContent);
        Assert.Equal("page", crumb.GetAttribute("aria-current"));
        Assert.Equal("navigation", cut.Find(".sx-crumbs").GetAttribute("role"));
    }

    [Fact]
    public void Breadcrumbs_list_every_segment_with_the_last_current()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, "src/Pages"));
        Assert.Equal(["", "Projects", "src", "Pages"], Crumbs(cut));
        var crumbs = cut.FindAll(".sx-crumb");
        Assert.Equal("All locations", crumbs[0].GetAttribute("aria-label"));
        Assert.Equal("page", crumbs[3].GetAttribute("aria-current"));
        Assert.Null(crumbs[2].GetAttribute("aria-current"));
    }

    [Fact]
    public void Root_folder_marks_the_location_crumb_current()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, ""));
        Assert.Equal(["", "Projects"], Crumbs(cut));
        Assert.Equal("page", cut.FindAll(".sx-crumb")[1].GetAttribute("aria-current"));
    }

    [Fact]
    public void Clicking_crumbs_navigates_within_the_location()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, "src/Pages/Admin"));
        cut.FindAll(".sx-crumb").Single(c => c.TextContent == "src").Click();
        cut.FindAll(".sx-crumb").Single(c => c.TextContent == "Projects").Click();
        cut.FindAll(".sx-crumb")[0].Click();
        Assert.Equal([new AddressTarget(Root, "src"), new AddressTarget(Root, ""), null], navigated);
        // Crumb clicks don't open the editor.
        Assert.False(cut.Instance.Editing);
    }

    [Fact]
    public void Folder_names_in_crumbs_render_as_text()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, "<img src=x onerror=alert(1)>/\"q'"));
        Assert.Equal(["", "Projects", "<img src=x onerror=alert(1)>", "\"q'"], Crumbs(cut));
        Assert.Empty(cut.FindAll("img"));
    }

    [Theory]
    [InlineData(SearchScope.AllLocations, null, "Search: ext:pdf — all locations")]
    [InlineData(SearchScope.Subtree, null, "Search: ext:pdf — in Projects/docs")]
    [InlineData(SearchScope.CurrentFolder, null, "Search: ext:pdf")]
    [InlineData(SearchScope.AllLocations, "All PDFs", "All PDFs")]
    public void Search_locations_describe_their_scope(SearchScope scope, string? title, string expected)
    {
        var cut = RenderBar(PaneLocation.Search("ext:pdf", scope, Root, "docs", title));
        Assert.Equal(expected, cut.Find(".sx-crumb-search").TextContent);
        Assert.Empty(cut.FindAll(".sx-crumb"));
    }

    [Fact]
    public void Clicking_the_bar_enters_edit_mode_with_the_current_path()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, "src/Pages"));
        cut.Find(".sx-crumbs").Click();
        Assert.True(cut.Instance.Editing);
        var input = cut.Find("input");
        Assert.Equal("Projects/src/Pages/", input.GetAttribute("value"));
        Assert.Equal("combobox", input.GetAttribute("role"));
        Assert.Contains("sx-editing", cut.Find(".sx-address").ClassList);
    }

    [Fact]
    public void Suggests_subfolders_but_not_files()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages")));
        cut.WaitForAssertion(() => Assert.Equal(["Projects/src/Pages/.cache", "Projects/src/Pages/Admin", "Projects/src/Pages/Shared"], Suggestions(cut)));
        Assert.Equal("true", cut.Find("input").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Hidden_folders_are_not_suggested_when_hidden_files_are_off()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages"), showHidden: false));
        cut.WaitForAssertion(() => Assert.Equal(["Projects/src/Pages/Admin", "Projects/src/Pages/Shared"], Suggestions(cut)));
    }

    [Fact]
    public void Partial_names_filter_suggestions_and_bare_words_include_locations()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src")));
        cut.Find("input").Input("Projects/src/Pr");
        cut.WaitForAssertion(() => Assert.Equal(["Projects/src/Program"], Suggestions(cut)));

        cut.Find("input").Input("Ph");
        cut.WaitForAssertion(() => Assert.Equal(["Photos"], Suggestions(cut)));

        cut.Find("input").Input("Pa");
        cut.WaitForAssertion(() => Assert.Equal(["Pages"], Suggestions(cut)));
    }

    [Fact]
    public void Unavailable_locations_are_not_listed_for_suggestions()
    {
        mounts[1].Status = MountStatus.NeedsPermission;
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "")));
        var before = Fs.ListCalls;
        cut.Find("input").Input("Photos/");
        cut.WaitForAssertion(() => Assert.Empty(Suggestions(cut)));
        Assert.Equal(before, Fs.ListCalls);
    }

    [Fact]
    public void Arrow_keys_highlight_and_tab_completes_a_suggestion()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages"), showHidden: false));
        cut.WaitForAssertion(() => Assert.Equal(2, Suggestions(cut).Count));
        Key(cut, "ArrowDown");
        Key(cut, "ArrowDown");
        var highlighted = cut.Find("[role=option][aria-selected=true]");
        Assert.Equal("Projects/src/Pages/Shared", highlighted.TextContent.Trim());
        Assert.Equal(highlighted.Id, cut.Find("input").GetAttribute("aria-activedescendant"));
        Key(cut, "ArrowDown");
        Assert.Equal("Projects/src/Pages/Admin", cut.Find("[role=option][aria-selected=true]").TextContent.Trim());
        Key(cut, "ArrowUp");
        Assert.Equal("Projects/src/Pages/Shared", cut.Find("[role=option][aria-selected=true]").TextContent.Trim());

        Key(cut, "Tab");
        Assert.Equal("Projects/src/Pages/Shared/", cut.Find("input").GetAttribute("value"));
        Assert.Empty(navigated);
    }

    [Fact]
    public void Enter_on_a_highlighted_suggestion_navigates_there()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages"), showHidden: false));
        cut.WaitForAssertion(() => Assert.Equal(2, Suggestions(cut).Count));
        Key(cut, "ArrowDown");
        Key(cut, "Enter");
        Assert.Equal(new AddressTarget(Root, "src/Pages/Admin"), Assert.Single(navigated));
        Assert.Equal(1, editEnded);
        Assert.False(cut.Instance.Editing);
    }

    [Fact]
    public void Clicking_a_suggestion_navigates_there()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages"), showHidden: false));
        cut.WaitForAssertion(() => Assert.Equal(2, Suggestions(cut).Count));
        cut.FindAll("[role=option]")[1].MouseDown();
        Assert.Equal(new AddressTarget(Root, "src/Pages/Shared"), Assert.Single(navigated));
    }

    [Theory]
    [InlineData("Photos/2024", "r2", "2024")]
    [InlineData("photos", "r2", "")]
    [InlineData("Admin", "r1", "src/Pages/Admin")]
    [InlineData("../..", "r1", "")]
    [InlineData("/docs", "r1", "docs")]
    [InlineData("\\docs\\", "r1", "docs")]
    [InlineData("Projects/src/./Pages/../Program", "r1", "src/Program")]
    public void Submitting_a_path_navigates_inside_a_mounted_location(string typed, string root, string path)
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages")));
        cut.Find("input").Input(typed);
        Key(cut, "Enter");
        Assert.Equal(new AddressTarget(root, path), Assert.Single(navigated));
        Assert.Equal(1, editEnded);
    }

    [Theory]
    [InlineData("../../..", "above the location's root")]
    [InlineData("Projects/../..", "above the location's root")]
    [InlineData("Photos/..", "above the location's root")]
    [InlineData("C:\\Windows\\System32", "Browsers don't expose disk paths")]
    [InlineData("~/secrets", "Browsers don't expose disk paths")]
    [InlineData("//server/share", "Browsers don't expose disk paths")]
    [InlineData("   ", "Type a path")]
    public void Paths_that_escape_a_root_are_refused(string typed, string message)
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src/Pages")));
        cut.Find("input").Input(typed);
        Key(cut, "Enter");
        Assert.Empty(navigated);
        Assert.Contains(message, cut.Find("[role=alert]").TextContent);
        Assert.True(cut.Instance.Editing);
    }

    [Fact]
    public void Unknown_location_from_the_start_view_is_refused()
    {
        var cut = Edit(RenderBar(PaneLocation.None));
        Assert.Equal("", cut.Find("input").GetAttribute("value"));
        cut.Find("input").Input("Nowhere/x");
        Key(cut, "Enter");
        Assert.Empty(navigated);
        Assert.Contains("No location named \"Nowhere\"", cut.Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Escape_cancels_editing_and_returns_focus()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src")));
        cut.Find("input").Input("docs");
        Key(cut, "Escape");
        Assert.False(cut.Instance.Editing);
        Assert.Empty(navigated);
        Assert.Equal(1, editEnded);
        Assert.NotEmpty(cut.FindAll(".sx-crumbs"));
    }

    [Fact]
    public void Leaving_the_field_cancels_editing()
    {
        var cut = Edit(RenderBar(PaneLocation.Folder(Root, "src")));
        cut.Find("input").Blur();
        Assert.False(cut.Instance.Editing);
        Assert.Equal(0, editEnded);
        Assert.Empty(navigated);
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        var cut = RenderBar(PaneLocation.Folder(Root, "src/Pages"));
        AssertNoFileWriteActions(cut);
    }
}
