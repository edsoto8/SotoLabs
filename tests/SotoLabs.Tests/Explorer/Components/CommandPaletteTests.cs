using Bunit;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class CommandPaletteTests : ExplorerComponentTestContext
{
    private sealed record Cmd(string Id, string Title, string Category, bool Available = true, string? Keywords = null);

    // A slice of the page's real command titles.
    private static readonly Cmd[] Commands =
    [
        new("nav.back", "Go back", "Navigation"),
        new("nav.refresh", "Refresh", "Navigation"),
        new("view.preview", "Toggle preview pane", "View"),
        new("view.sidebar", "Toggle sidebar", "View", Keywords: "tree"),
        new("view.hidden", "Toggle hidden files", "View"),
        new("view.fullscreen", "Toggle full screen", "View"),
        new("view.dual", "Toggle dual pane", "View"),
        new("preview.find", "Find in preview", "Preview"),
        new("search.cancel", "Cancel search", "Search", Available: false),
        new("file.properties", "Properties", "File"),
    ];

    private readonly List<(string Mode, string Query)> calls = [];
    private PaletteItem? executed;
    private int closed;

    /// <summary>Mirrors the page's command provider: fuzzy title match, keyword fallback, unavailable last.</summary>
    private IReadOnlyList<PaletteItem> Provider(string mode, string query)
    {
        calls.Add((mode, query));
        if (mode == "bookmarks")
        {
            return [new PaletteItem { Title = "Docs", Group = "Bookmarks", Icon = "star" }];
        }

        if (mode == "files")
        {
            return [new PaletteItem { Title = "<img src=x onerror=alert(1)>.txt", Detail = "Projects/\"quote'", Icon = "file" }];
        }

        var tokens = FuzzyMatcher.Tokenize(query);
        if (tokens.Length == 0)
        {
            return Commands.GroupBy(c => c.Category).SelectMany(g => g.Select(c => Item(c, g.Key, null, 0))).ToList();
        }

        var items = new List<PaletteItem>();
        foreach (var c in Commands)
        {
            var ranges = new List<MatchRange>();
            var score = FuzzyMatcher.ScoreAll(tokens, c.Title, c.Title.ToLowerInvariant(), true, ranges);
            if (score <= 0)
            {
                var extra = c.Category + " " + c.Keywords;
                score = FuzzyMatcher.ScoreAll(tokens, extra, extra.ToLowerInvariant(), false) / 3;
                ranges.Clear();
            }

            if (score <= 0) continue;
            if (!c.Available) score -= 200;
            items.Add(Item(c, "", ranges, score));
        }

        return items.OrderByDescending(i => i.Score).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static PaletteItem Item(Cmd c, string group, IReadOnlyList<MatchRange>? ranges, int score) => new()
    {
        Title = c.Title,
        Meta = c.Category,
        Group = group,
        Ranges = ranges,
        Disabled = !c.Available,
        Score = score,
        CommandId = c.Id,
        Shortcut = c.Id == "view.preview" ? "Shift+Space" : null,
    };

    private IRenderedComponent<CommandPalette> RenderPalette(string initial = "", string mode = "commands",
        Func<string, string, IReadOnlyList<PaletteItem>>? provider = null, Func<string, string, string?>? footer = null) =>
        Render<CommandPalette>(p => p
            .Add(x => x.Mode, mode)
            .Add(x => x.InitialQuery, initial)
            .Add(x => x.Provider, provider ?? Provider)
            .Add(x => x.FooterProvider, footer)
            .Add(x => x.OnExecute, (PaletteItem i) => executed = i)
            .Add(x => x.OnClose, () => closed++));

    private static List<string> Titles(IRenderedComponent<CommandPalette> cut) =>
        cut.FindAll("[role=option] .sx-pi-title").Select(t => t.TextContent).ToList();

    private static string Highlighted(IRenderedComponent<CommandPalette> cut) =>
        cut.Find("[role=option][aria-selected=true] .sx-pi-title").TextContent;

    private static void Key(IRenderedComponent<CommandPalette> cut, string key, bool ctrl = false) =>
        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl });

    [Fact]
    public void Fuzzy_query_ranks_toggle_preview_pane_first()
    {
        var cut = RenderPalette("tog pre");
        var titles = Titles(cut);
        Assert.Equal("Toggle preview pane", titles[0]);
        Assert.DoesNotContain("Go back", titles);
        Assert.Equal("Toggle preview pane", Highlighted(cut));
        Assert.Equal("sx-pi-0", cut.Find("input").GetAttribute("aria-activedescendant"));
    }

    [Fact]
    public void Matched_characters_are_wrapped_in_marks()
    {
        var cut = RenderPalette("tog pre");
        var title = cut.FindAll("[role=option] .sx-pi-title")[0];
        Assert.Equal(["Tog", "pre"], title.QuerySelectorAll("mark").Select(m => m.TextContent));
        Assert.Equal("Toggle preview pane", title.TextContent);
    }

    [Fact]
    public void Typing_filters_through_the_provider()
    {
        var cut = RenderPalette();
        cut.Find("input").Input("hidden");
        Assert.Equal("Toggle hidden files", Titles(cut)[0]);
        Assert.Equal(("commands", "hidden"), calls[^1]);
        cut.Find("input").Input("zzzz");
        Assert.Empty(Titles(cut));
        Assert.Equal("No matching commands", cut.Find(".sx-palette-empty").TextContent);
    }

    [Fact]
    public void Keywords_find_commands_whose_title_does_not_match_and_highlight_nothing()
    {
        var cut = RenderPalette("tree");
        var sidebar = cut.FindAll("[role=option] .sx-pi-title").Single(t => t.TextContent == "Toggle sidebar");
        Assert.Empty(sidebar.QuerySelectorAll("mark"));
    }

    [Fact]
    public void Group_headers_precede_their_items_when_the_query_is_empty()
    {
        var cut = RenderPalette();
        var headers = cut.FindAll(".sx-palette-group").Select(g => g.TextContent).ToList();
        Assert.Equal(["Navigation", "View", "Preview", "Search", "File"], headers);
        var first = cut.Find(".sx-palette-list").Children;
        Assert.Equal("Navigation", first[0].TextContent);
        Assert.Equal("presentation", first[0].GetAttribute("role"));
        Assert.Equal("option", first[1].GetAttribute("role"));
    }

    [Fact]
    public void Items_without_a_group_get_no_empty_header()
    {
        var cut = RenderPalette("toggle");
        Assert.NotEmpty(Titles(cut));
        Assert.Empty(cut.FindAll(".sx-palette-group"));
    }

    [Fact]
    public void Arrow_keys_move_the_selection_and_enter_executes_it()
    {
        var cut = RenderPalette("toggle");
        var titles = Titles(cut);
        Assert.Equal(titles[0], Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal(titles[1], Highlighted(cut));
        Key(cut, "ArrowDown");
        Key(cut, "ArrowUp");
        Assert.Equal(titles[1], Highlighted(cut));
        Assert.Equal("sx-pi-1", cut.Find("input").GetAttribute("aria-activedescendant"));
        Key(cut, "Enter");
        Assert.Equal(titles[1], executed?.Title);
        Assert.Equal(0, closed);
    }

    [Fact]
    public void Arrow_up_stops_at_the_first_item()
    {
        var cut = RenderPalette("toggle");
        Key(cut, "ArrowUp");
        Assert.Equal(Titles(cut)[0], Highlighted(cut));
    }

    [Fact]
    public void Disabled_items_are_skipped_and_never_executed()
    {
        // "cancel search" is unavailable: it is listed (disabled) but cannot run.
        var cut = RenderPalette("search");
        var options = cut.FindAll("[role=option]");
        var disabled = options.Single(o => o.TextContent.Contains("Cancel search"));
        Assert.Equal("true", disabled.GetAttribute("aria-disabled"));
        Assert.Contains("sx-disabled", disabled.ClassList);

        disabled.MouseDown();
        Assert.Null(executed);
    }

    [Fact]
    public void Keyboard_never_lands_on_a_disabled_item_at_the_end_of_the_list()
    {
        PaletteItem I(string t, bool disabled = false) => new() { Title = t, Disabled = disabled };
        var cut = RenderPalette(provider: (_, _) => [I("Alpha", true), I("Beta"), I("Gamma", true), I("Delta"), I("Omega", true)]);
        Assert.Equal("Beta", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Delta", Highlighted(cut));
        Key(cut, "ArrowDown");
        Assert.Equal("Delta", Highlighted(cut));
        Key(cut, "PageDown");
        Assert.Equal("Delta", Highlighted(cut));
        Key(cut, "PageUp");
        Assert.Equal("Beta", Highlighted(cut));
        Key(cut, "ArrowUp");
        Assert.Equal("Beta", Highlighted(cut));
        Key(cut, "Enter");
        Assert.Equal("Beta", executed?.Title);
    }

    [Fact]
    public void All_disabled_selects_nothing_and_enter_does_nothing()
    {
        var cut = RenderPalette(provider: (_, _) => [new PaletteItem { Title = "Only", Disabled = true }]);
        Assert.Empty(cut.FindAll("[role=option][aria-selected=true]"));
        Assert.Null(cut.Find("input").GetAttribute("aria-activedescendant"));
        Key(cut, "ArrowDown");
        Key(cut, "Enter");
        Assert.Null(executed);
    }

    [Fact]
    public void Clicking_an_item_executes_it()
    {
        var cut = RenderPalette("toggle");
        cut.FindAll("[role=option]")[2].MouseDown();
        Assert.Equal(Titles(cut)[2], executed?.Title);
    }

    [Fact]
    public void Escape_closes_without_executing()
    {
        var cut = RenderPalette("tog");
        Key(cut, "Escape");
        Assert.Equal(1, closed);
        Assert.Null(executed);
    }

    [Fact]
    public void Pressing_the_opening_shortcut_again_closes()
    {
        var cut = RenderPalette();
        Key(cut, "k", ctrl: true);
        Assert.Equal(1, closed);

        var files = RenderPalette(mode: "files");
        Key(files, "p", ctrl: true);
        Assert.Equal(2, closed);
        Key(files, "k", ctrl: true);
        Assert.Equal(2, closed);
    }

    [Fact]
    public void Clicking_the_backdrop_closes()
    {
        var cut = RenderPalette();
        cut.Find(".sx-overlay").MouseDown();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Dialog_semantics_and_shortcut_hints()
    {
        var cut = RenderPalette("tog pre");
        var dialog = cut.Find("[role=dialog]");
        Assert.Equal("true", dialog.GetAttribute("aria-modal"));
        Assert.Equal("Command palette", dialog.GetAttribute("aria-label"));
        Assert.Equal("combobox", cut.Find("input").GetAttribute("role"));
        Assert.Equal("Shift+Space", cut.Find("[role=option] kbd").TextContent);
        Assert.Equal("View", cut.Find("[role=option] .sx-pi-meta").TextContent);
    }

    [Fact]
    public void Quick_open_prefixes_switch_mode()
    {
        var cut = RenderPalette(mode: "files");
        Assert.Equal("Quick Open", cut.Find("[role=dialog]").GetAttribute("aria-label"));
        Assert.Equal(("files", ""), calls[^1]);

        cut.Find("input").Input(">tog pre");
        Assert.Equal(("commands", "tog pre"), calls[^1]);
        Assert.Equal("Command palette", cut.Find("[role=dialog]").GetAttribute("aria-label"));
        Assert.Equal("Toggle preview pane", Titles(cut)[0]);

        cut.Find("input").Input("@do");
        Assert.Equal(("bookmarks", "do"), calls[^1]);
        Assert.Equal("Go to bookmark", cut.Find("[role=dialog]").GetAttribute("aria-label"));
    }

    [Fact]
    public void Footer_states_what_was_searched()
    {
        var cut = RenderPalette(mode: "files", footer: (mode, _) => mode == "files" ? "Unindexed locations are not searched." : null);
        Assert.Equal("Unindexed locations are not searched.", cut.Find(".sx-palette-footer").TextContent);
        cut.Find("input").Input(">x");
        Assert.Empty(cut.FindAll(".sx-palette-footer"));
    }

    [Fact]
    public void File_names_render_as_text()
    {
        var cut = RenderPalette(mode: "files");
        Assert.Equal("<img src=x onerror=alert(1)>.txt", Titles(cut)[0]);
        Assert.Equal("Projects/\"quote'", cut.Find(".sx-pi-detail").TextContent);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void Refresh_requeries_the_provider()
    {
        var results = new List<PaletteItem> { new() { Title = "Old" } };
        var cut = RenderPalette(provider: (_, _) => results.ToList());
        results[0] = new PaletteItem { Title = "New" };
        cut.InvokeAsync(cut.Instance.Refresh);
        Assert.Equal(["New"], Titles(cut));
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        var cut = RenderPalette();
        AssertNoFileWriteActions(cut);
    }
}
