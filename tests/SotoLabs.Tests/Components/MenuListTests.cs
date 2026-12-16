using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Notepad.Components;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Tests.Components;

public class MenuListTests : NotepadTestContext
{
    private static readonly MenuEntry Open = new() { Label = "Open", Command = "open", Shortcut = "Ctrl+O" };
    private static readonly MenuEntry Save = new() { Label = "Save", Command = "save", Enabled = false };
    private static readonly MenuEntry Exit = new() { Label = "Exit", Command = "exit" };
    private static readonly MenuEntry Wrap = new() { Label = "Word wrap", Command = "wordWrap", Checked = true };
    private static readonly MenuEntry Recent = new()
    {
        Label = "Recent",
        Children = [new MenuEntry { Label = "a.txt", Command = "openRecent", Argument = "a" }],
    };

    private static readonly IReadOnlyList<MenuEntry> Entries = [Open, MenuEntry.Separator, Save, Recent, Wrap, Exit];

    private readonly List<MenuEntry> selected = [];
    private readonly List<int> navigated = [];
    private int closed;

    private IRenderedComponent<MenuList> RenderMenu(bool highlightFirst = false, bool nested = false) => Render<MenuList>(p => p
        .Add(x => x.Entries, Entries)
        .Add(x => x.HighlightFirst, highlightFirst)
        .Add(x => x.Nested, nested)
        .Add(x => x.X, 10.5)
        .Add(x => x.Y, 20)
        .Add(x => x.OnSelect, (MenuEntry e) => selected.Add(e))
        .Add(x => x.OnClose, () => closed++)
        .Add(x => x.OnNavigate, (int d) => navigated.Add(d)));

    private static void Key(IRenderedComponent<MenuList> cut, string key) =>
        cut.Find("[role=menu]").KeyDown(new KeyboardEventArgs { Key = key });

    private static string? Highlighted(IRenderedComponent<MenuList> cut) =>
        cut.FindAll(".np-menu > .np-highlighted .np-menu-label").SingleOrDefault()?.TextContent;

    [Fact]
    public void Renders_roles_and_states()
    {
        var cut = RenderMenu();
        Assert.Equal(5, cut.FindAll(".np-menu > .np-menu-item").Count);
        Assert.Single(cut.FindAll("[role=separator]"));
        var save = cut.FindAll(".np-menu-item")[1];
        Assert.Equal("true", save.GetAttribute("aria-disabled"));
        Assert.Contains("np-disabled", save.ClassList);
        var recent = cut.FindAll(".np-menu-item")[2];
        Assert.Equal("menu", recent.GetAttribute("aria-haspopup"));
        Assert.Equal("false", recent.GetAttribute("aria-expanded"));
        var wrap = cut.FindAll(".np-menu-item")[3];
        Assert.Equal("menuitemcheckbox", wrap.GetAttribute("role"));
        Assert.Equal("true", wrap.GetAttribute("aria-checked"));
        Assert.Equal("Ctrl+O", cut.Find(".np-menu-shortcut").TextContent);
        Assert.Equal("left:10.5px;top:20px", cut.Find("[role=menu]").GetAttribute("style"));
    }

    [Fact]
    public void Nothing_is_highlighted_initially_unless_requested()
    {
        Assert.Null(Highlighted(RenderMenu()));
        Assert.Null(RenderMenu().Find("[role=menu]").GetAttribute("aria-activedescendant"));
        Assert.Equal("Open", Highlighted(RenderMenu(highlightFirst: true)));
    }

    [Fact]
    public void ArrowDown_moves_highlight_and_skips_separators()
    {
        var cut = RenderMenu();
        Key(cut, "ArrowDown");
        Assert.Equal("Open", Highlighted(cut));
        var activeId = cut.Find("[role=menu]").GetAttribute("aria-activedescendant");
        Assert.Equal(activeId, cut.Find(".np-highlighted").Id);

        Key(cut, "ArrowDown");
        Assert.Equal("Save", Highlighted(cut)); // separator skipped; disabled items can be highlighted
    }

    [Fact]
    public void Arrow_navigation_wraps()
    {
        var cut = RenderMenu(highlightFirst: true);
        Key(cut, "ArrowUp");
        Assert.Equal("Exit", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Open", Highlighted(cut));
    }

    [Fact]
    public void Home_and_End()
    {
        var cut = RenderMenu();
        Key(cut, "End");
        Assert.Equal("Exit", Highlighted(cut));
        Key(cut, "Home");
        Assert.Equal("Open", Highlighted(cut));
    }

    [Fact]
    public void Enter_selects_highlighted_entry()
    {
        var cut = RenderMenu();
        Key(cut, "ArrowDown");
        Key(cut, "Enter");
        Assert.Equal([Open], selected);
    }

    [Fact]
    public void Space_selects_highlighted_entry()
    {
        var cut = RenderMenu();
        Key(cut, "End");
        Key(cut, " ");
        Assert.Equal([Exit], selected);
    }

    [Fact]
    public void Enter_without_highlight_does_nothing()
    {
        var cut = RenderMenu();
        Key(cut, "Enter");
        Assert.Empty(selected);
    }

    [Fact]
    public void Disabled_items_are_not_selectable()
    {
        var cut = RenderMenu();
        Key(cut, "ArrowDown");
        Key(cut, "ArrowDown");
        Assert.Equal("Save", Highlighted(cut));
        Key(cut, "Enter");
        cut.FindAll(".np-menu-item")[1].Click();
        Assert.Empty(selected);
    }

    [Fact]
    public void Click_selects_enabled_item()
    {
        var cut = RenderMenu();
        cut.FindAll(".np-menu-item")[4].Click();
        Assert.Equal([Exit], selected);
    }

    [Theory]
    [InlineData("Escape")]
    [InlineData("Tab")]
    public void Escape_and_tab_close(string key)
    {
        var cut = RenderMenu();
        Key(cut, key);
        Assert.Equal(1, closed);
        Assert.Empty(selected);
    }

    [Fact]
    public void Type_ahead_jumps_to_matching_label()
    {
        var cut = RenderMenu();
        Key(cut, "e");
        Assert.Equal("Exit", Highlighted(cut));
        Key(cut, "W");
        Assert.Equal("Word wrap", Highlighted(cut));
        Key(cut, "o");
        Assert.Equal("Open", Highlighted(cut));
    }

    [Fact]
    public void Submenu_opens_with_ArrowRight_and_Enter_selects_child()
    {
        var cut = RenderMenu();
        Key(cut, "ArrowDown");
        Key(cut, "ArrowDown");
        Key(cut, "ArrowDown");
        Assert.Equal("Recent", Highlighted(cut));
        Key(cut, "ArrowRight");

        var menus = cut.FindAll("[role=menu]");
        Assert.Equal(2, menus.Count);
        Assert.Contains("np-menu-nested", menus[1].ClassList);
        Assert.Equal("true", cut.FindAll(".np-menu-item")[2].GetAttribute("aria-expanded"));

        // Nested menus highlight their first item; Enter there selects the child entry.
        menus[1].KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal("a.txt", Assert.Single(selected).Label);
        Assert.Empty(navigated);
    }

    [Fact]
    public void Enter_on_submenu_entry_opens_it_instead_of_selecting()
    {
        var cut = RenderMenu();
        cut.FindAll(".np-menu-item")[2].Click();
        Assert.Empty(selected);
        Assert.Equal(2, cut.FindAll("[role=menu]").Count);
    }

    [Fact]
    public void Left_and_right_at_top_level_navigate_between_menus()
    {
        var cut = RenderMenu(highlightFirst: true);
        Key(cut, "ArrowRight");
        Key(cut, "ArrowLeft");
        Assert.Equal([1, -1], navigated);
        Assert.Equal(0, closed);
    }

    [Fact]
    public void ArrowLeft_in_nested_menu_closes_it()
    {
        var cut = RenderMenu(nested: true);
        Assert.Null(cut.Find("[role=menu]").GetAttribute("style"));
        Key(cut, "ArrowLeft");
        Assert.Equal(1, closed);
        Assert.Empty(navigated);
    }
}
