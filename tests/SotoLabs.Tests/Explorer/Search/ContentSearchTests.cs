using System.Diagnostics;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

public class ContentSearchTests
{
    private static ContentMatcher Matcher(string pattern, bool regex = false, bool matchCase = false, bool wholeWord = false)
    {
        var m = ContentMatcher.Create(new ContentOptions { Pattern = pattern, Regex = regex, MatchCase = matchCase, WholeWord = wholeWord }, out var error);
        Assert.Null(error);
        return m!;
    }

    [Fact]
    public void Reports_one_based_lines_and_match_offsets()
    {
        var matches = Matcher("needle").FindMatches("first\r\nhay needle hay\nnothing\nNEEDLE again");
        Assert.Equal(2, matches.Count);
        Assert.Equal(new SotoLabs.Explorer.Models.ContentMatch(2, "hay needle hay", 4, 6), matches[0]);
        Assert.Equal(4, matches[1].Line);
        Assert.Equal(0, matches[1].MatchStart);
    }

    [Fact]
    public void Match_case()
    {
        var matches = Matcher("Needle", matchCase: true).FindMatches("needle\nNeedle");
        Assert.Equal(2, Assert.Single(matches).Line);
    }

    [Fact]
    public void Whole_word_literal()
    {
        var m = Matcher("cat", wholeWord: true);
        Assert.Empty(m.FindMatches("concatenate\ncats"));
        Assert.Equal([3, 4, 5], m.FindMatches("concatenate\ncats\ncat\n(cat)\nbobcat cat").Select(x => x.Line));
        var last = m.FindMatches("bobcat cat").Single();
        Assert.Equal(7, last.MatchStart);
    }

    [Fact]
    public void Whole_word_regex()
    {
        var m = Matcher(@"ca\w", regex: true, wholeWord: true);
        Assert.Equal([2], m.FindMatches("scar\ncat").Select(x => x.Line));
    }

    [Fact]
    public void Regex_is_case_insensitive_by_default()
    {
        Assert.Single(Matcher("^select", regex: true).FindMatches("  x\nSELECT 1"));
        Assert.Empty(Matcher("^select", regex: true, matchCase: true).FindMatches("SELECT 1"));
    }

    [Fact]
    public void Invalid_regex_is_reported()
    {
        Assert.Null(ContentMatcher.Create(new ContentOptions { Pattern = "(oops", Regex = true }, out var error));
        Assert.StartsWith("Invalid regular expression", error);
        Assert.Null(ContentMatcher.Create(new ContentOptions { Pattern = "" }, out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Catastrophic_pattern_runs_in_linear_time()
    {
        var text = new string('a', 50_000) + "!";
        var m = Matcher("(a+)+$", regex: true);
        Assert.False(m.UsesFallbackEngine);
        var sw = Stopwatch.StartNew();
        var matches = m.FindMatches(text);
        sw.Stop();
        Assert.Empty(matches);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Backreferences_fall_back_to_a_timed_engine()
    {
        var m = Matcher(@"(\w)\1", regex: true);
        Assert.True(m.UsesFallbackEngine);
        Assert.Equal([2], m.FindMatches("abc\nbook").Select(x => x.Line));
    }

    [Fact]
    public void Long_lines_are_trimmed_around_the_match()
    {
        var line = new string('x', 500) + "TARGET" + new string('y', 500);
        var match = Matcher("target").FindMatches(line).Single();
        Assert.StartsWith("…", match.Snippet);
        Assert.EndsWith("…", match.Snippet);
        Assert.True(match.Snippet.Length <= ContentMatcher.SnippetLength + 2);
        Assert.Equal("TARGET", match.Snippet.Substring(match.MatchStart, match.MatchLength));
    }

    [Fact]
    public void Leading_whitespace_is_trimmed_and_offsets_follow()
    {
        var match = Matcher("x").FindMatches("\t\t    int x;").Single();
        Assert.Equal("int x;", match.Snippet);
        Assert.Equal(4, match.MatchStart);
    }

    [Fact]
    public void Control_characters_are_sanitized()
    {
        var match = Matcher("b").FindMatches("a\u0007b").Single();
        Assert.Equal("a\uFFFDb", match.Snippet);
    }

    [Fact]
    public void Max_matches_per_file()
    {
        var text = string.Join('\n', Enumerable.Repeat("hit", 200));
        Assert.Equal(50, Matcher("hit").FindMatches(text, 50).Count);
    }

    [Fact]
    public void Empty_text_has_no_matches()
    {
        Assert.Empty(Matcher("a").FindMatches(""));
    }
}
