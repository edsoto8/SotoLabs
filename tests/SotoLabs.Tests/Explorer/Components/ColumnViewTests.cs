using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class ColumnViewTests : ExplorerComponentTestContext
{
    private readonly ExplorerSettings settings = new();
    private readonly List<ColumnView.ColumnNavigate> navigations = [];

    public ColumnViewTests()
    {
        Fs.AddFile(Root, "src/Pages/Index.razor", "x", 1710408360000)
            .AddFile(Root, "src/Pages/<img src=x onerror=alert(1)>.razor", "x")
            .AddDirectory(Root, "src/Pages/Shared")
            .AddFile(Root, "src/Program.cs", "x")
            .AddFile(Root, "readme.md", "x");
    }

    private async Task<PaneState> PaneAt(string path)
    {
        var pane = new PaneState { Location = PaneLocation.Folder(Root, path), ViewMode = ViewMode.Columns };
        var listing = await Navigation.GetListingAsync(Root, path);
        pane.SetItems(listing.Entries, showHidden: true);
        return pane;
    }

    private IRenderedComponent<ColumnView> RenderColumns(PaneState pane) =>
        Render<ColumnView>(p => p
            .Add(x => x.Pane, pane)
            .Add(x => x.Settings, settings)
            .Add(x => x.RootName, "Projects")
            .Add(x => x.RenderKey, 1L)
            .Add(x => x.OnNavigate, (ColumnView.ColumnNavigate n) => navigations.Add(n)));

    [Fact]
    public async Task Shows_ancestor_columns_with_the_trail_marked()
    {
        var cut = RenderColumns(await PaneAt("src/Pages"));
        Assert.Equal(["Projects", "src", "Pages"], cut.FindAll(".sx-column-title").Take(3).Select(t => t.TextContent));
        var trail = cut.FindAll(".sx-ancestor .sx-trail .sx-name").Select(n => n.TextContent).ToList();
        Assert.Equal(["src", "Pages"], trail);
    }

    [Fact]
    public async Task Clicking_an_ancestor_entry_navigates()
    {
        var cut = RenderColumns(await PaneAt("src/Pages"));
        cut.FindAll(".sx-ancestor .sx-row").Single(r => r.TextContent.Contains("readme.md")).Click();
        Assert.Equal(new ColumnView.ColumnNavigate(Root, "", "readme.md", false), Assert.Single(navigations));
    }

    [Fact]
    public async Task File_under_the_cursor_shows_real_metadata_or_a_dash()
    {
        var pane = await PaneAt("src/Pages");
        Assert.True(pane.FocusName("<img src=x onerror=alert(1)>.razor"));
        var cut = RenderColumns(pane);
        var info = cut.Find(".sx-file-info");
        Assert.Equal("<img src=x onerror=alert(1)>.razor", info.QuerySelector(".sx-info-name")!.TextContent);
        var values = info.QuerySelectorAll("dd").Select(d => d.TextContent).ToList();
        Assert.Equal("Razor component", values[0]);
        Assert.Equal("—", values[1]);
        Assert.Equal("—", values[2]);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public async Task Folder_under_the_cursor_previews_its_contents()
    {
        var pane = await PaneAt("src");
        Assert.True(pane.FocusName("Pages"));
        var cut = RenderColumns(pane);
        cut.WaitForAssertion(() => Assert.Equal(["Shared", "<img src=x onerror=alert(1)>.razor", "Index.razor"],
            cut.FindAll(".sx-next .sx-name").Select(n => n.TextContent)));
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public async Task Current_column_is_a_selectable_listbox()
    {
        var pane = await PaneAt("src");
        pane.MoveTo(1, extend: false);
        var cut = RenderColumns(pane);
        var list = cut.Find(".sx-current [role=listbox]");
        Assert.Equal("src", list.GetAttribute("aria-label"));
        Assert.Equal("sx-c0-1", list.GetAttribute("aria-activedescendant"));
        Assert.Equal(["false", "true"], cut.FindAll(".sx-current [role=option]").Select(o => o.GetAttribute("aria-selected")));
    }

    [Fact]
    public async Task Offers_no_file_changing_actions()
    {
        AssertNoFileWriteActions(RenderColumns(await PaneAt("src/Pages")));
    }
}
