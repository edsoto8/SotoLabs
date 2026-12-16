using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Notepad.Components;

namespace SotoLabs.Tests.Components;

public class FindReplacePanelTests : NotepadTestContext
{
    private readonly List<bool> finds = [];
    private int closes;

    private IRenderedComponent<FindReplacePanel> RenderPanel(bool replaceMode = false, string findText = "abc") =>
        Render<FindReplacePanel>(p => p
            .Add(x => x.FindText, findText)
            .Add(x => x.ReplaceMode, replaceMode)
            .Add(x => x.StatusText, "2 of 5")
            .Add(x => x.OnFind, (bool forward) => finds.Add(forward))
            .Add(x => x.OnClose, () => closes++));

    // Keys are sent to the Find box; Escape is handled by the whole panel, Enter by the text boxes.
    private static void Key(IRenderedComponent<FindReplacePanel> cut, string key, bool shift = false, bool ctrl = false, bool alt = false, bool meta = false) =>
        cut.Find(key == "Escape" ? ".np-find" : "input[aria-label='Find']")
            .KeyDown(new KeyboardEventArgs { Key = key, ShiftKey = shift, CtrlKey = ctrl, AltKey = alt, MetaKey = meta });

    [Fact]
    public void Enter_in_replace_box_finds_next()
    {
        var cut = RenderPanel(replaceMode: true);
        cut.Find("input[aria-label='Replace with']").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal([true], finds);
    }

    [Fact]
    public void Enter_on_a_button_does_not_also_find()
    {
        // Pressing Enter on "Replace" must only replace; finding as well would move past the match first.
        var cut = RenderPanel(replaceMode: true);
        cut.Find(".np-find").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Empty(finds);
    }

    [Fact]
    public void Enter_finds_next()
    {
        var cut = RenderPanel();
        Key(cut, "Enter");
        Assert.Equal([true], finds);
    }

    [Fact]
    public void Shift_enter_finds_previous()
    {
        var cut = RenderPanel();
        Key(cut, "Enter", shift: true);
        Assert.Equal([false], finds);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Enter_with_modifiers_is_ignored(bool ctrl, bool alt, bool meta)
    {
        var cut = RenderPanel();
        Key(cut, "Enter", ctrl: ctrl, alt: alt, meta: meta);
        Assert.Empty(finds);
    }

    [Fact]
    public void Escape_closes()
    {
        var cut = RenderPanel();
        Key(cut, "Escape");
        Assert.Equal(1, closes);
        Assert.Empty(finds);
    }

    [Fact]
    public void Other_keys_do_nothing()
    {
        var cut = RenderPanel();
        Key(cut, "a");
        Key(cut, "F3");
        Assert.Empty(finds);
        Assert.Equal(0, closes);
    }

    [Fact]
    public void Replace_row_only_in_replace_mode()
    {
        var find = RenderPanel(replaceMode: false);
        Assert.Empty(find.FindAll(".np-replace-row"));
        Assert.Equal("Find", find.Find(".np-find").GetAttribute("aria-label"));
        Assert.Equal("false", find.Find(".np-find-toggle").GetAttribute("aria-expanded"));

        var replace = RenderPanel(replaceMode: true);
        Assert.Single(replace.FindAll(".np-replace-row"));
        Assert.Equal("Find and replace", replace.Find(".np-find").GetAttribute("aria-label"));
        Assert.Equal("true", replace.Find(".np-find-toggle").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Toggle_requests_replace_mode_change()
    {
        bool? requested = null;
        var cut = Render<FindReplacePanel>(p => p
            .Add(x => x.ReplaceMode, false)
            .Add(x => x.ReplaceModeChanged, (bool v) => requested = v));
        cut.Find(".np-find-toggle").Click();
        Assert.True(requested);
    }

    [Fact]
    public void Buttons_are_disabled_without_query()
    {
        var cut = RenderPanel(replaceMode: true, findText: "");
        Assert.True(cut.Find("[aria-label='Find next']").HasAttribute("disabled"));
        Assert.True(cut.Find("[aria-label='Find previous']").HasAttribute("disabled"));
        Assert.All(cut.FindAll(".np-replace-row button"), b => Assert.True(b.HasAttribute("disabled")));

        var enabled = RenderPanel(replaceMode: true, findText: "x");
        Assert.False(enabled.Find("[aria-label='Find next']").HasAttribute("disabled"));
        Assert.All(enabled.FindAll(".np-replace-row button"), b => Assert.False(b.HasAttribute("disabled")));
    }

    [Fact]
    public void Find_buttons_raise_OnFind()
    {
        var cut = RenderPanel();
        cut.Find("[aria-label='Find next']").Click();
        cut.Find("[aria-label='Find previous']").Click();
        Assert.Equal([true, false], finds);
    }

    [Fact]
    public void Close_button_raises_OnClose()
    {
        var cut = RenderPanel();
        cut.Find("[aria-label='Close find']").Click();
        Assert.Equal(1, closes);
    }

    [Fact]
    public void Inputs_raise_text_changed_callbacks()
    {
        string? find = null;
        string? replace = null;
        var cut = Render<FindReplacePanel>(p => p
            .Add(x => x.ReplaceMode, true)
            .Add(x => x.FindTextChanged, (string v) => find = v)
            .Add(x => x.ReplaceTextChanged, (string v) => replace = v));

        cut.Find("input[aria-label='Find']").Input("needle");
        cut.Find("input[aria-label='Replace with']").Input("thread");
        Assert.Equal("needle", find);
        Assert.Equal("thread", replace);
    }

    [Fact]
    public void Replace_buttons_raise_callbacks()
    {
        var replaced = 0;
        var replacedAll = 0;
        var cut = Render<FindReplacePanel>(p => p
            .Add(x => x.FindText, "a")
            .Add(x => x.ReplaceMode, true)
            .Add(x => x.OnReplace, () => replaced++)
            .Add(x => x.OnReplaceAll, () => replacedAll++));

        var buttons = cut.FindAll(".np-replace-row button");
        buttons[0].Click();
        buttons[1].Click();
        Assert.Equal(1, replaced);
        Assert.Equal(1, replacedAll);
    }

    [Fact]
    public void Options_toggle_shows_match_case_and_wrap_checkboxes()
    {
        bool? matchCase = null;
        var cut = Render<FindReplacePanel>(p => p
            .Add(x => x.MatchCase, false)
            .Add(x => x.WrapAround, true)
            .Add(x => x.MatchCaseChanged, (bool v) => matchCase = v));

        Assert.Empty(cut.FindAll(".np-find-options"));
        cut.Find("[aria-label='Search options']").Click();
        var boxes = cut.FindAll(".np-find-options input[type=checkbox]");
        Assert.Equal(2, boxes.Count);
        Assert.False(boxes[0].HasAttribute("checked"));
        Assert.True(boxes[1].HasAttribute("checked"));

        boxes[0].Change(true);
        Assert.True(matchCase);
    }

    [Fact]
    public void Shows_status_text()
    {
        Assert.Equal("2 of 5", RenderPanel().Find(".np-find-status").TextContent);
    }
}
