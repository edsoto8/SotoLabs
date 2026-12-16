using System.Globalization;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Notepad.Components;
using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Components;

public class NotepadStatusBarTests : NotepadTestContext
{
    public NotepadStatusBarTests()
    {
        // Character counts use "N0"; pin the culture so group separators are deterministic.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
    }

    private EditorStatusStore Store => Services.GetRequiredService<EditorStatusStore>();

    private IRenderedComponent<NotepadStatusBar> RenderBar(int zoom = 100) => Render<NotepadStatusBar>(p => p
        .Add(x => x.ZoomPercent, zoom)
        .Add(x => x.LineEndingText, "Windows (CRLF)")
        .Add(x => x.EncodingText, "UTF-8"));

    private static string Text(IRenderedComponent<NotepadStatusBar> cut, string selector) => cut.Find(selector).TextContent.Trim();

    [Fact]
    public void Renders_defaults()
    {
        var cut = RenderBar();
        Assert.Equal("Ln 1, Col 1", Text(cut, ".np-status-position"));
        Assert.Equal("0 characters", Text(cut, ".np-status-count"));
        Assert.Equal("100%", Text(cut, ".np-status-zoom"));
        Assert.Contains("Windows (CRLF)", cut.Markup);
        Assert.Contains("UTF-8", cut.Markup);
    }

    [Fact]
    public void Shows_position_and_character_count()
    {
        Store.Update(new EditorState { Line = 3, Column = 5, Length = 1234 });
        var cut = RenderBar();
        Assert.Equal("Ln 3, Col 5", Text(cut, ".np-status-position"));
        Assert.Equal("1,234 characters", Text(cut, ".np-status-count"));
    }

    [Fact]
    public void Singular_character()
    {
        Store.Update(new EditorState { Length = 1 });
        Assert.Equal("1 character", Text(RenderBar(), ".np-status-count"));
    }

    [Fact]
    public void Selection_shows_x_of_n_characters()
    {
        Store.Update(new EditorState { SelectionStart = 10, SelectionEnd = 2, Length = 2500 });
        Assert.Equal("8 of 2,500 characters", Text(RenderBar(), ".np-status-count"));
    }

    [Fact]
    public void Selection_of_single_character_document()
    {
        Store.Update(new EditorState { SelectionStart = 0, SelectionEnd = 1, Length = 1 });
        Assert.Equal("1 of 1 character", Text(RenderBar(), ".np-status-count"));
    }

    [Theory]
    [InlineData(25)]
    [InlineData(150)]
    [InlineData(500)]
    public void Shows_zoom_percent(int zoom)
    {
        Assert.Equal($"{zoom}%", Text(RenderBar(zoom), ".np-status-zoom"));
    }

    [Fact]
    public void Re_renders_when_the_store_changes()
    {
        var cut = RenderBar();
        Store.Update(new EditorState { Line = 7, Column = 2, Length = 42 });
        cut.WaitForAssertion(() =>
        {
            Assert.Equal("Ln 7, Col 2", Text(cut, ".np-status-position"));
            Assert.Equal("42 characters", Text(cut, ".np-status-count"));
        });

        Store.Reset();
        cut.WaitForAssertion(() => Assert.Equal("Ln 1, Col 1", Text(cut, ".np-status-position")));
    }

    [Fact]
    public void Re_renders_when_zoom_parameter_changes()
    {
        var cut = RenderBar();
        cut.Render(p => p.Add(x => x.ZoomPercent, 130));
        Assert.Equal("130%", Text(cut, ".np-status-zoom"));
    }

    [Fact]
    public void Buttons_raise_menu_callbacks()
    {
        var lineEnding = 0;
        var encoding = 0;
        var cut = Render<NotepadStatusBar>(p => p
            .Add(x => x.OnLineEndingMenu, () => lineEnding++)
            .Add(x => x.OnEncodingMenu, () => encoding++));

        var buttons = cut.FindAll("button.np-status-button");
        buttons[0].Click();
        buttons[1].Click();
        Assert.Equal(1, lineEnding);
        Assert.Equal(1, encoding);
    }

    [Fact]
    public async Task Unsubscribes_on_dispose()
    {
        RenderBar();
        await DisposeComponentsAsync();
        var exception = Record.Exception(() => Store.Update(new EditorState { Line = 99 }));
        Assert.Null(exception);
    }
}
