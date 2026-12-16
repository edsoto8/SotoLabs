using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;

namespace SotoLabs.Tests.Explorer.Components;

public class SxDialogTests : ExplorerComponentTestContext
{
    private int closed;

    private IRenderedComponent<SxDialog> RenderDialog(bool closeOnBackdrop = true, RenderFragment? footer = null) =>
        Render<SxDialog>(p => p
            .Add(x => x.Title, "Properties — <b>a</b>.txt")
            .Add(x => x.Icon, "info")
            .Add(x => x.Width, "520px")
            .Add(x => x.CloseOnBackdrop, closeOnBackdrop)
            .Add(x => x.Footer, footer)
            .AddChildContent("<p class=\"body\">Body</p>")
            .Add(x => x.OnClose, () => closed++));

    [Fact]
    public void Has_a_labelled_modal_dialog()
    {
        var cut = RenderDialog();
        var dialog = cut.Find("[role=dialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        var title = cut.Find("h2");
        Assert.Equal("Properties — <b>a</b>.txt", title.TextContent);
        Assert.Empty(title.Children);
        Assert.Equal(title.Id, dialog.GetAttribute("aria-labelledby"));
        Assert.Equal("width:520px", dialog.GetAttribute("style"));
        Assert.Equal("Body", cut.Find(".sx-dialog-body .body").TextContent);
        Assert.Empty(cut.FindAll("footer"));
    }

    [Fact]
    public void Each_dialog_gets_its_own_title_id()
    {
        var a = RenderDialog();
        var b = RenderDialog();
        Assert.NotEqual(a.Find("h2").Id, b.Find("h2").Id);
    }

    [Fact]
    public void Footer_is_rendered_when_given()
    {
        var cut = RenderDialog(footer: b => b.AddMarkupContent(0, "<span class=\"f\">OK</span>"));
        Assert.Equal("OK", cut.Find("footer .f").TextContent);
    }

    [Fact]
    public void Escape_closes()
    {
        var cut = RenderDialog();
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(0, closed);
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Close_button_closes()
    {
        var cut = RenderDialog();
        cut.Find("button[aria-label=Close]").Click();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Backdrop_closes_when_allowed()
    {
        var cut = RenderDialog(closeOnBackdrop: true);
        cut.Find(".sx-overlay").MouseDown();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Backdrop_does_not_close_when_disallowed()
    {
        var cut = RenderDialog(closeOnBackdrop: false);
        cut.Find(".sx-overlay").MouseDown();
        Assert.Equal(0, closed);
        cut.Find("[role=dialog]").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Pressing_inside_the_dialog_does_not_reach_the_backdrop()
    {
        var cut = RenderDialog();
        // Propagation stops at the dialog, so the press never bubbles to the backdrop's handler.
        Assert.Throws<MissingEventHandlerException>(() => cut.Find(".sx-dialog-body .body").MouseDown());
        Assert.Equal(0, closed);
    }
}
