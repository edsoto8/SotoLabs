using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;

namespace SotoLabs.Tests.Explorer.Components;

public class ContextMenuTests : ExplorerComponentTestContext
{
    private readonly List<ContextMenu.MenuItem> selected = [];
    private int closed;

    // The page's file menu shape: commands, separators, a disabled item.
    private static readonly ContextMenu.MenuItem[] FileItems =
    [
        new("Quick Look", "file.quickLook", "Space"),
        new("Open a copy in Notepad", "file.notepad", Disabled: true),
        new("Download a copy", "file.download"),
        ContextMenu.MenuItem.Sep,
        new("Bookmark…", "bookmark.selected"),
        ContextMenu.MenuItem.Sep,
        new("Copy name", "file.copyName"),
        new("Copy relative path", "file.copyPath"),
        new("Copy name without extension", "file.copyNameNoExt"),
        ContextMenu.MenuItem.Sep,
        new("Properties", "file.properties", "Alt+Enter"),
    ];

    private IRenderedComponent<ContextMenu> RenderMenu(IReadOnlyList<ContextMenu.MenuItem>? items = null, double x = 12.5, double y = 40) =>
        Render<ContextMenu>(p => p
            .Add(c => c.Items, items ?? FileItems)
            .Add(c => c.X, x)
            .Add(c => c.Y, y)
            .Add(c => c.Label, "report.pdf")
            .Add(c => c.OnSelect, (ContextMenu.MenuItem i) => selected.Add(i))
            .Add(c => c.OnClose, () => closed++));

    private static string Highlighted(IRenderedComponent<ContextMenu> cut) => cut.Find(".sx-menu-item.sx-highlighted .sx-menu-label").TextContent;

    private static void Key(IRenderedComponent<ContextMenu> cut, string key) => cut.Find("[role=menu]").KeyDown(new KeyboardEventArgs { Key = key });

    [Fact]
    public void Renders_items_separators_and_shortcuts()
    {
        var cut = RenderMenu();
        var menu = cut.Find("[role=menu]");
        Assert.Equal("report.pdf", menu.GetAttribute("aria-label"));
        Assert.Equal("left:12.5px;top:40px", menu.GetAttribute("style"));
        Assert.Equal(8, cut.FindAll("[role=menuitem]").Count);
        Assert.Equal(3, cut.FindAll("[role=separator]").Count);
        Assert.Equal("Alt+Enter", cut.FindAll("[role=menuitem]").Last().QuerySelector(".sx-menu-shortcut")!.TextContent);
    }

    [Fact]
    public void Position_uses_invariant_number_format()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var cut = RenderMenu(x: 10.25, y: 3.5);
            Assert.Equal("left:10.25px;top:3.5px", cut.Find("[role=menu]").GetAttribute("style"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Disabled_items_are_marked_and_cannot_run()
    {
        var cut = RenderMenu();
        var notepad = cut.FindAll("[role=menuitem]").Single(i => i.TextContent.Contains("Notepad"));
        Assert.Equal("true", notepad.GetAttribute("aria-disabled"));
        Assert.Contains("sx-disabled", notepad.ClassList);
        notepad.Click();
        Assert.Empty(selected);
    }

    [Fact]
    public void First_enabled_item_starts_highlighted()
    {
        var cut = RenderMenu([new ContextMenu.MenuItem("Disabled", Disabled: true), ContextMenu.MenuItem.Sep, new ContextMenu.MenuItem("Open")]);
        Assert.Equal("Open", Highlighted(cut));
        Assert.Equal("sx-mi-2", cut.Find("[role=menu]").GetAttribute("aria-activedescendant"));
    }

    [Fact]
    public void Arrows_skip_separators_and_disabled_items_and_wrap()
    {
        var cut = RenderMenu();
        Assert.Equal("Quick Look", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Download a copy", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Bookmark…", Highlighted(cut));
        Key(cut, "ArrowUp");
        Key(cut, "ArrowUp");
        Assert.Equal("Quick Look", Highlighted(cut));
        Key(cut, "ArrowUp");
        Assert.Equal("Properties", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Quick Look", Highlighted(cut));
    }

    [Fact]
    public void Home_and_end_jump_to_the_ends()
    {
        var cut = RenderMenu();
        Key(cut, "End");
        Assert.Equal("Properties", Highlighted(cut));
        Key(cut, "Home");
        Assert.Equal("Quick Look", Highlighted(cut));
    }

    [Fact]
    public void Letters_jump_to_matching_items_and_cycle()
    {
        var cut = RenderMenu();
        Key(cut, "c");
        Assert.Equal("Copy name", Highlighted(cut));
        Key(cut, "C");
        Assert.Equal("Copy relative path", Highlighted(cut));
        Key(cut, "c");
        Assert.Equal("Copy name without extension", Highlighted(cut));
        Key(cut, "c");
        Assert.Equal("Copy name", Highlighted(cut));
        // "O" only matches the disabled Notepad item: nothing changes.
        Key(cut, "o");
        Assert.Equal("Copy name", Highlighted(cut));
        Key(cut, "x");
        Assert.Equal("Copy name", Highlighted(cut));
    }

    [Fact]
    public void Enter_and_space_run_the_highlighted_item()
    {
        var cut = RenderMenu();
        Key(cut, "End");
        Key(cut, "Enter");
        Key(cut, "Home");
        Key(cut, " ");
        Assert.Equal(["file.properties", "file.quickLook"], selected.Select(s => s.Command));
        Assert.Equal(0, closed);
    }

    [Fact]
    public void Clicking_an_item_runs_it()
    {
        var cut = RenderMenu();
        cut.FindAll("[role=menuitem]").Single(i => i.TextContent.Contains("Copy relative path")).Click();
        Assert.Equal("file.copyPath", Assert.Single(selected).Command);
    }

    [Theory]
    [InlineData("Escape")]
    [InlineData("Tab")]
    [InlineData("F10")]
    [InlineData("ContextMenu")]
    public void Closing_keys_close_without_running(string key)
    {
        var cut = RenderMenu();
        Key(cut, key);
        Assert.Equal(1, closed);
        Assert.Empty(selected);
    }

    [Fact]
    public void Clicking_outside_closes()
    {
        var cut = RenderMenu();
        cut.Find(".sx-menu-catcher").MouseDown();
        cut.Find(".sx-menu-catcher").ContextMenu();
        Assert.Equal(2, closed);
    }

    [Fact]
    public void Menu_of_only_disabled_items_runs_nothing()
    {
        var cut = RenderMenu([new ContextMenu.MenuItem("A", Disabled: true), ContextMenu.MenuItem.Sep]);
        Assert.Null(cut.Find("[role=menu]").GetAttribute("aria-activedescendant"));
        Key(cut, "ArrowDown");
        Key(cut, "End");
        Key(cut, "Enter");
        Assert.Empty(selected);
    }

    [Fact]
    public void Labels_render_as_text()
    {
        var cut = RenderMenu([new ContextMenu.MenuItem("<img src=x onerror=alert(1)>")]);
        Assert.Equal("<img src=x onerror=alert(1)>", cut.Find(".sx-menu-label").TextContent);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void File_menu_offers_no_file_changing_actions()
    {
        var cut = RenderMenu();
        AssertNoFileWriteActions(cut);
    }
}
