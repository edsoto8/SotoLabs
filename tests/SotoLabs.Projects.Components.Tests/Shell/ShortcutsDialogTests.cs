using SotoLabs.Projects.Components.Shell;

namespace SotoLabs.Projects.ComponentTests;

public sealed class ShortcutsDialogTests : ProjectsTestContext
{
    [Fact]
    public void Renders_the_three_shortcut_sections_in_a_modal_dialog()
    {
        var cut = Render<ShortcutsDialog>();

        var dialog = cut.Find("[role=dialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        Assert.Equal("Keyboard shortcuts", cut.Find("#" + dialog.GetAttribute("aria-labelledby")).TextContent);
        Assert.Equal(["Anywhere", "On a board", "While editing"], cut.FindAll("section h3").Select(h => h.TextContent));
        Assert.Contains(cut.FindAll("section:nth-of-type(2) td"), td => td.TextContent == "Open or close filters");
    }

    [Fact]
    public void Close_button_closes_the_dialog_in_ui_state()
    {
        Ui.ShortcutsOpen = true;
        var notified = 0;
        Ui.Changed += () => notified++;
        var cut = Render<ShortcutsDialog>();

        cut.Find("button[data-modal-close]").Click();

        Assert.False(Ui.ShortcutsOpen);
        Assert.True(notified > 0);
    }
}
