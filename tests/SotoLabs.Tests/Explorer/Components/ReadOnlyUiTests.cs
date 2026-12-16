using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

/// <summary>
/// The explorer is read-only: no command, palette entry or control offers to create, rename, move,
/// edit or delete the user's files. Managing the app's own records (removing a bookmark or a
/// mounted location, renaming a location's label) is allowed — it never touches files.
/// </summary>
public class ReadOnlyUiTests : ExplorerComponentTestContext
{
    private static readonly IReadOnlyList<ExplorerCommand> Commands = PageCommands.Load();

    private static bool OffersFileWrite(string text)
    {
        var t = text.ToLowerInvariant();
        return FileWriteActions.Any(p => System.Text.RegularExpressions.Regex.IsMatch(t, $@"\b{System.Text.RegularExpressions.Regex.Escape(p)}\b"));
    }

    /// <summary>The page's provider for an empty or typed query (availability is not evaluated outside the page).</summary>
    private static IReadOnlyList<PaletteItem> Provider(string mode, string query)
    {
        var tokens = FuzzyMatcher.Tokenize(query);
        var palette = Commands.Where(c => c.InPalette);
        if (tokens.Length == 0)
        {
            return palette.GroupBy(c => c.Category).SelectMany(g => g.Select(c => new PaletteItem { Title = c.Title, Detail = c.Description.Length > 0 ? c.Description : null, Group = g.Key, CommandId = c.Id })).ToList();
        }

        var items = new List<PaletteItem>();
        foreach (var c in palette)
        {
            var ranges = new List<MatchRange>();
            var score = FuzzyMatcher.ScoreAll(tokens, c.Title, c.Title.ToLowerInvariant(), true, ranges);
            if (score <= 0)
            {
                var extra = c.Category + " " + c.Keywords + " " + c.Description;
                score = FuzzyMatcher.ScoreAll(tokens, extra, extra.ToLowerInvariant(), false) / 3;
                ranges.Clear();
            }

            if (score > 0) items.Add(new PaletteItem { Title = c.Title, Ranges = ranges, Score = score, CommandId = c.Id });
        }

        return items.OrderByDescending(i => i.Score).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase).Take(60).ToList();
    }

    [Fact]
    public void The_command_registry_has_no_file_changing_command()
    {
        Assert.NotEmpty(Commands);
        var offending = Commands.Where(c => OffersFileWrite(c.Title + " " + c.Description)).Select(c => $"{c.Id}: {c.Title}").ToList();
        Assert.Empty(offending);
    }

    [Fact]
    public void Removing_and_editing_only_applies_to_bookmarks_and_locations()
    {
        var mutating = Commands.Where(c => System.Text.RegularExpressions.Regex.IsMatch(c.Title, @"\b(Remove|Edit|Rename|Move|Delete)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(c => c.Title).ToList();
        Assert.All(mutating, t => Assert.Matches(@"(?i)\b(bookmark|tab|address)\b", t));
    }

    [Fact]
    public void Command_palette_lists_no_file_changing_action()
    {
        var cut = Render<CommandPalette>(p => p.Add(x => x.Provider, Provider));
        Assert.True(cut.FindAll("[role=option]").Count > 50);
        AssertNoFileWriteActions(cut);
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("rename")]
    [InlineData("new folder")]
    [InlineData("move file")]
    public void Searching_the_palette_for_file_operations_finds_none(string query)
    {
        var cut = Render<CommandPalette>(p => p.Add(x => x.Provider, Provider).Add(x => x.InitialQuery, query));
        AssertNoFileWriteActions(cut);
    }

    [Fact]
    public void Real_commands_rank_toggle_preview_pane_first_for_tog_pre()
    {
        var cut = Render<CommandPalette>(p => p.Add(x => x.Provider, Provider).Add(x => x.InitialQuery, "tog pre"));
        var first = cut.Find("[role=option]");
        Assert.Equal("Toggle preview pane", first.QuerySelector(".sx-pi-title")!.TextContent);
        Assert.Equal("true", first.GetAttribute("aria-selected"));
        Assert.Equal(["Tog", "pre"], first.QuerySelectorAll("mark").Select(m => m.TextContent));
    }

    [Fact]
    public void Help_lists_no_file_changing_shortcut()
    {
        var overrides = new Dictionary<string, List<string>>();
        var cut = Render<HelpDialog>(p => p
            .Add(x => x.Commands, Commands)
            .Add(x => x.DisplayKeys, c => PageCommands.DisplayKeys(c, overrides, false, false))
            .Add(x => x.VimKeys, c => PageCommands.VimKeys(c, overrides, false))
            .Add(x => x.Capabilities, new BrowserCapabilities()));
        var titles = cut.FindAll(".sx-keys-table tr").Select(r => r.Children[0].TextContent).ToList();
        Assert.NotEmpty(titles);
        Assert.DoesNotContain(titles, OffersFileWrite);
    }
}

public class HighlightedTextAndIconTests : ExplorerComponentTestContext
{
    private IRenderedComponent<HighlightedText> RenderText(string text, params MatchRange[] ranges) =>
        Render<HighlightedText>(p => p.Add(x => x.Text, text).Add(x => x.Ranges, ranges));

    [Fact]
    public void Without_ranges_renders_plain_text()
    {
        var cut = RenderText("<b>x</b>");
        Assert.Equal("<b>x</b>", string.Concat(cut.Nodes.Select(n => n.TextContent)));
        Assert.Empty(cut.FindAll("b"));
        Assert.Empty(cut.FindAll("mark"));
    }

    [Fact]
    public void Ranges_become_marks()
    {
        var cut = RenderText("Toggle preview pane", new MatchRange(0, 3), new MatchRange(7, 3));
        Assert.Equal(["Tog", "pre"], cut.FindAll("mark").Select(m => m.TextContent));
    }

    [Fact]
    public void Overlapping_and_out_of_range_ranges_are_clamped()
    {
        var cut = RenderText("abcdef", new MatchRange(1, 3), new MatchRange(2, 3), new MatchRange(50, 2), new MatchRange(-4, 2));
        Assert.Equal(["bcd", "e"], cut.FindAll("mark").Select(m => m.TextContent));
        Assert.Equal("abcdef", string.Concat(cut.Nodes.Select(n => n.TextContent)));
    }

    [Fact]
    public void Icons_are_decorative()
    {
        var cut = Render<Icon>(p => p.Add(x => x.Name, "folder").Add(x => x.Size, 20).Add(x => x.Class, "sx-k-folder"));
        var svg = cut.Find("svg");
        Assert.Equal("true", svg.GetAttribute("aria-hidden"));
        Assert.Equal("false", svg.GetAttribute("focusable"));
        Assert.Equal("20", svg.GetAttribute("width"));
        Assert.Contains("sx-k-folder", svg.ClassList);
        Assert.NotEmpty(Render<Icon>(p => p.Add(x => x.Name, "no-such-icon")).FindAll("svg path"));
    }

    [Fact]
    public void Thumbnail_shows_the_image_or_falls_back_to_an_icon()
    {
        Fs.AddFile(Root, "img/a.png", "", size: 10);
        var ok = Render<Thumbnail>(p => p.Add(x => x.Entry, File("img/a.png", 10)).Add(x => x.Owner, "thumbs-1"));
        ok.WaitForAssertion(() => Assert.Equal("blob:test/r1/img/a.png", ok.Find("img.sx-thumb").GetAttribute("src")));
        Assert.Equal("", ok.Find("img").GetAttribute("alt"));

        var missing = Render<Thumbnail>(p => p.Add(x => x.Entry, File("img/missing.png")).Add(x => x.Owner, "thumbs-1"));
        Assert.Empty(missing.FindAll("img"));
        Assert.NotEmpty(missing.FindAll("svg"));
    }
}
