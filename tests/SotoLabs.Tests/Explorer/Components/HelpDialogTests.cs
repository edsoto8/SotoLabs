using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class HelpDialogTests : ExplorerComponentTestContext
{
    private static readonly IReadOnlyList<ExplorerCommand> RealCommands = PageCommands.Load();

    private readonly Dictionary<string, List<string>> overrides = [];
    private readonly List<string> sections = [];
    private int closed;

    private static ExplorerCommand Command(string id, string title, string category, string[] keys, string context = CommandContext.Global,
        bool palette = true, bool vim = false, string description = "") => new()
    {
        Id = id, Title = title, Category = category, Keys = keys, Context = context, InPalette = palette, Vim = vim, Description = description,
        Execute = _ => Task.CompletedTask,
    };

    private IRenderedComponent<HelpDialog> RenderHelp(IReadOnlyList<ExplorerCommand>? commands = null, string section = "shortcuts", bool isMac = false,
        bool vimMode = false, BrowserCapabilities? capabilities = null) =>
        Render<HelpDialog>(p => p
            .Add(x => x.Section, section)
            .Add(x => x.SectionChanged, (string s) => sections.Add(s))
            .Add(x => x.Commands, commands ?? RealCommands)
            .Add(x => x.DisplayKeys, c => PageCommands.DisplayKeys(c, overrides, isMac, vimMode))
            .Add(x => x.VimKeys, c => PageCommands.VimKeys(c, overrides, isMac))
            .Add(x => x.Capabilities, capabilities ?? new BrowserCapabilities())
            .Add(x => x.IsMac, isMac)
            .Add(x => x.VimMode, vimMode)
            .Add(x => x.OnClose, () => closed++));

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<HelpDialog> cut, string title) =>
        cut.FindAll(".sx-keys-table tr").First(r => r.Children[0].ChildNodes[0].TextContent.Trim() == title);

    private static List<string> Keys(AngleSharp.Dom.IElement row) => row.QuerySelectorAll("kbd").Select(k => k.TextContent).ToList();

    [Fact]
    public void Renders_every_shortcut_of_the_real_command_set()
    {
        var cut = RenderHelp();
        Assert.Equal("File Explorer help", cut.Find("h2").TextContent);
        Assert.True(cut.FindAll(".sx-keys-table tr").Count > 100);
        Assert.Equal(["Alt+P", "Shift+Space"], Keys(Row(cut, "Toggle preview pane")).Order());
        Assert.Equal(["Ctrl+K", "Ctrl+Shift+P"], Keys(Row(cut, "Show all commands")));
    }

    [Fact]
    public void Plus_key_bindings_render_in_the_shortcut_table()
    {
        // Regression: formatting "+" and "mod++" used to throw while rendering help.
        var cut = RenderHelp();
        var zoom = cut.FindAll(".sx-keys-table tr").Where(r => r.Children[0].TextContent.Trim() == "Zoom in").ToList();
        Assert.NotEmpty(zoom);
        Assert.All(zoom, r => Assert.Contains("+", Keys(r)));
        Assert.Contains(zoom, r => Keys(r).Contains("Ctrl+="));
    }

    [Theory]
    [InlineData(false, "Ctrl++")]
    [InlineData(true, "⌘+")]
    public void Custom_mod_plus_binding_renders(bool isMac, string expected)
    {
        overrides["preview.zoomIn"] = ["mod++", "+"];
        var cut = RenderHelp(isMac: isMac);
        var row = cut.FindAll(".sx-keys-table tr").Single(r => r.Children[1].TextContent == "Preview pane" && r.Children[0].TextContent.Trim() == "Zoom in");
        Assert.Equal([expected, "+"], Keys(row));
    }

    [Fact]
    public void Bare_plus_and_mod_plus_render_for_a_minimal_command_list()
    {
        // Shift is implied by punctuation keys, so "shift+=" is shown as "=".
        var cut = RenderHelp([Command("z.in", "Zoom in", "Preview", ["+", "mod++", "shift+=", "alt+shift++"])]);
        Assert.Equal(["+", "Ctrl++", "=", "Alt++"], Keys(cut.Find(".sx-keys-table tr")));
    }

    [Fact]
    public void Mac_shortcuts_use_symbols()
    {
        var cut = RenderHelp(isMac: true);
        Assert.Equal(["⌘K", "⇧⌘P"], Keys(Row(cut, "Show all commands")));
    }

    [Fact]
    public void Context_column_names_non_global_contexts()
    {
        var cut = RenderHelp();
        Assert.Equal("", Row(cut, "Toggle preview pane").Children[1].TextContent);
        Assert.Equal("Sidebar", Row(cut, "Remove bookmark").Children[1].TextContent);
    }

    [Fact]
    public void Vim_keys_are_listed_separately_unless_vim_mode_is_on()
    {
        var commands = new[]
        {
            Command("list.down", "Next item", "Selection", ["arrowdown", "j"], CommandContext.List),
            Command("vim.only", "Quick Open (Vim)", "General", ["f"], vim: true),
        };
        var cut = RenderHelp(commands);
        var row = cut.Find(".sx-keys-table tr");
        Assert.Equal(["↓"], Keys(row));
        Assert.Contains("Vim: J", row.TextContent);
        Assert.DoesNotContain("Quick Open (Vim)", cut.Markup);

        var vim = RenderHelp(commands, vimMode: true);
        Assert.Contains("Quick Open (Vim)", vim.Markup);
        Assert.Equal(["↓", "J"], Keys(vim.Find(".sx-keys-table tr")));
    }

    [Fact]
    public void Commands_without_keys_outside_the_palette_are_not_listed()
    {
        var cut = RenderHelp([Command("a", "Listed", "G", []), Command("b", "Hidden", "G", [], palette: false)]);
        Assert.Contains("Listed", cut.Find(".sx-keys-table").TextContent);
        Assert.DoesNotContain("Hidden", cut.Find(".sx-keys-table").TextContent);
    }

    [Fact]
    public void Search_filters_by_title_category_and_key()
    {
        var cut = RenderHelp();
        var search = cut.Find("input[type=search]");
        Assert.Equal("Search shortcuts", search.GetAttribute("aria-label"));

        search.Input("preview pane");
        Assert.Equal(["Toggle preview pane"], cut.FindAll(".sx-keys-table tr").Select(r => r.Children[0].ChildNodes[0].TextContent.Trim()));

        cut.Find("input[type=search]").Input("Tabs");
        Assert.Equal(["Tabs"], cut.FindAll("h3").Select(h => h.TextContent).Where(h => h != "Notes"));

        cut.Find("input[type=search]").Input("Ctrl+=");
        Assert.NotEmpty(cut.FindAll(".sx-keys-table tr"));
        Assert.All(cut.FindAll(".sx-keys-table tr"), r => Assert.True(
            Keys(r).Any(k => k.Contains("Ctrl+=", StringComparison.OrdinalIgnoreCase)) || r.TextContent.Contains("Ctrl+=", StringComparison.OrdinalIgnoreCase)));

        cut.Find("input[type=search]").Input("shift+space");
        Assert.Contains("Toggle preview pane", cut.Find(".sx-keys-table").TextContent);

        cut.Find("input[type=search]").Input("zzzz-no-match");
        Assert.Empty(cut.FindAll(".sx-keys-table"));
        Assert.Contains("Notes", cut.FindAll("h3").Select(h => h.TextContent));
    }

    [Fact]
    public void Filtering_on_plus_shows_plus_bindings()
    {
        overrides["preview.zoomIn"] = ["mod++"];
        var cut = RenderHelp();
        cut.Find("input[type=search]").Input("++");
        var rows = cut.FindAll(".sx-keys-table tr");
        Assert.NotEmpty(rows);
        Assert.Contains(rows, r => Keys(r).Contains("Ctrl++"));
    }

    [Fact]
    public void Tabs_report_section_changes()
    {
        var cut = RenderHelp();
        var tabs = cut.FindAll("[role=tab]");
        Assert.Equal(["Keyboard shortcuts", "Search syntax", "Privacy and safety", "Browser support", "About"], tabs.Select(t => t.TextContent));
        Assert.Equal("true", tabs[0].GetAttribute("aria-selected"));
        tabs[1].Click();
        Assert.Equal(["search"], sections);
    }

    [Fact]
    public void Search_syntax_tab_documents_operators_and_completeness()
    {
        var cut = RenderHelp(section: "search");
        Assert.Equal("true", cut.FindAll("[role=tab]")[1].GetAttribute("aria-selected"));
        var syntax = cut.FindAll("table code").Select(c => c.TextContent).ToList();
        foreach (var op in new[] { "ext:", "name:", "path:", "type:", "size:", "modified:", "\"exact phrase\"", "-word" })
        {
            Assert.Contains(op, syntax);
        }

        Assert.Contains("Ctrl+F", cut.Markup);
        Assert.Contains("never silently treated as searched", cut.Markup);
        Assert.Empty(cut.FindAll("input[type=search]"));
    }

    [Fact]
    public void Privacy_tab_states_read_only()
    {
        var cut = RenderHelp(section: "privacy");
        Assert.Contains("File Explorer asks only for read access", cut.Find(".sx-help-body").TextContent);
        Assert.Contains("never runs them", cut.Find(".sx-help-body").TextContent);
    }

    [Fact]
    public void Browser_support_tab_reflects_detected_capabilities()
    {
        var cut = RenderHelp(section: "compat", capabilities: new BrowserCapabilities { DirectoryPicker = true, Clipboard = false });
        var rows = cut.FindAll(".sx-help-body tr");
        Assert.Contains("✓ Available", rows.Single(r => r.TextContent.Contains("Live folder access")).TextContent);
        Assert.Contains("✗ Not available", rows.Single(r => r.TextContent.Contains("Clipboard")).TextContent);
    }

    [Fact]
    public void Escape_closes()
    {
        var cut = RenderHelp();
        cut.Find("[role=dialog]").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(1, closed);
    }

    [Theory]
    [InlineData("shortcuts")]
    [InlineData("search")]
    [InlineData("privacy")]
    [InlineData("compat")]
    [InlineData("about")]
    public void Offers_no_file_changing_actions(string section)
    {
        AssertNoFileWriteActions(RenderHelp(section: section));
    }
}
