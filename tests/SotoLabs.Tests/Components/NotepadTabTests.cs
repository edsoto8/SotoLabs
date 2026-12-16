using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Notepad.Components;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Tests.Components;

public class NotepadTabTests : NotepadTestContext
{
    private readonly List<string> closed = [];
    private readonly List<string> activated = [];

    private IRenderedComponent<NotepadTab> RenderTab(NotepadDocument doc, bool active = true) => Render<NotepadTab>(p => p
        .Add(x => x.Document, doc)
        .Add(x => x.IsActive, active)
        .Add(x => x.OnClose, (string id) => closed.Add(id))
        .Add(x => x.OnActivate, (string id) => activated.Add(id)));

    [Fact]
    public void Middle_button_release_closes_the_tab()
    {
        var doc = new NotepadDocument { Name = "a.txt" };
        var cut = RenderTab(doc);
        cut.Find("[role=tab]").MouseUp(new MouseEventArgs { Button = 1 });
        Assert.Equal([doc.Id], closed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Other_buttons_do_not_close(long button)
    {
        var cut = RenderTab(new NotepadDocument { Name = "a.txt" });
        cut.Find("[role=tab]").MouseUp(new MouseEventArgs { Button = button });
        Assert.Empty(closed);
    }

    [Fact]
    public void Accessible_name_includes_unsaved_state()
    {
        var doc = new NotepadDocument { Name = "notes.txt" };
        var cut = RenderTab(doc);
        Assert.Equal("notes.txt", cut.Find("[role=tab]").GetAttribute("aria-label"));

        doc.TextModified = true;
        cut.Render();
        Assert.Equal("notes.txt, unsaved changes", cut.Find("[role=tab]").GetAttribute("aria-label"));
        Assert.Equal("true", cut.Find(".np-tab-dot").GetAttribute("aria-hidden"));
    }

    [Fact]
    public void Untitled_tab_is_named_after_its_first_words()
    {
        var doc = new NotepadDocument { ContentTitle = "Shopping list", TextModified = true };
        var cut = RenderTab(doc);
        Assert.Equal("Shopping list", cut.Find(".np-tab-name").TextContent);
        Assert.Equal("Shopping list, unsaved changes", cut.Find("[role=tab]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Close_button_is_a_pointer_shortcut_outside_the_accessibility_tree()
    {
        var cut = RenderTab(new NotepadDocument { Name = "a.txt" });
        var button = cut.Find(".np-tab-close");
        Assert.Equal("true", button.GetAttribute("aria-hidden"));
        Assert.Equal("SPAN", button.TagName);
        button.Click();
        Assert.Single(closed);
        Assert.Empty(activated);
    }
}
