using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class SearchServiceTests
{
    private static readonly SearchOptions Wrap = new(MatchCase: false, WrapAround: true);
    private static readonly SearchOptions NoWrap = new(MatchCase: false, WrapAround: false);
    private static readonly SearchOptions CaseWrap = new(MatchCase: true, WrapAround: true);

    private readonly SearchService search = new();

    // ---------------- Degenerate input ----------------

    [Fact]
    public void Empty_query_never_matches()
    {
        Assert.Null(search.FindNext("abc", "", 0, Wrap));
        Assert.Null(search.FindPrevious("abc", "", 3, Wrap));
        Assert.Null(search.FindNext("abc", null!, 0, Wrap));
        Assert.Equal(0, search.CountMatches("abc", "", false));
        Assert.Equal(0, search.MatchOrdinal("abc", "", 0, false));
        Assert.False(search.IsMatch("abc", 0, 0, "", false));
        Assert.Equal(new ReplaceAllResult(0, 0, 0, ""), search.ReplaceAll("abc", "", "x", false));
    }

    [Fact]
    public void Query_longer_than_text_never_matches()
    {
        Assert.Null(search.FindNext("ab", "abc", 0, Wrap));
        Assert.Null(search.FindPrevious("ab", "abc", 2, Wrap));
        Assert.Equal(0, search.CountMatches("ab", "abc", false));
        Assert.Equal(0, search.ReplaceAll("ab", "abc", "x", false).Count);
    }

    [Fact]
    public void Empty_text_never_matches()
    {
        Assert.Null(search.FindNext("", "a", 0, Wrap));
        Assert.Null(search.FindPrevious("", "a", 0, Wrap));
        Assert.Equal(0, search.CountMatches("", "a", true));
    }

    // ---------------- FindNext ----------------

    [Fact]
    public void FindNext_finds_at_or_after_from()
    {
        Assert.Equal(new SearchMatch(0, 3, false), search.FindNext("abc abc", "abc", 0, Wrap));
        Assert.Equal(new SearchMatch(4, 3, false), search.FindNext("abc abc", "abc", 1, Wrap));
        Assert.Equal(new SearchMatch(4, 3, false), search.FindNext("abc abc", "abc", 4, Wrap));
    }

    [Fact]
    public void FindNext_wraps_only_when_allowed()
    {
        Assert.Equal(new SearchMatch(0, 3, true), search.FindNext("abc abc", "abc", 5, Wrap));
        Assert.Null(search.FindNext("abc abc", "abc", 5, NoWrap));
    }

    [Fact]
    public void FindNext_from_start_without_match_does_not_report_wrap()
    {
        Assert.Null(search.FindNext("abc", "x", 0, Wrap));
    }

    [Fact]
    public void FindNext_clamps_out_of_range_offsets()
    {
        Assert.Equal(new SearchMatch(0, 1, true), search.FindNext("abc", "a", 100, Wrap));
        Assert.Equal(new SearchMatch(0, 1, false), search.FindNext("abc", "a", -5, NoWrap));
    }

    [Fact]
    public void FindNext_wraps_to_a_match_that_straddles_the_start_offset()
    {
        Assert.Equal(new SearchMatch(0, 3, true), search.FindNext("abc", "abc", 1, Wrap));
    }

    // ---------------- FindPrevious ----------------

    [Fact]
    public void FindPrevious_finds_last_match_starting_before_offset()
    {
        Assert.Equal(new SearchMatch(4, 3, false), search.FindPrevious("abc abc", "abc", 7, Wrap));
        Assert.Equal(new SearchMatch(4, 3, false), search.FindPrevious("abc abc", "abc", 5, Wrap)); // may extend past offset
        Assert.Equal(new SearchMatch(0, 3, false), search.FindPrevious("abc abc", "abc", 4, Wrap));
        Assert.Equal(new SearchMatch(0, 3, false), search.FindPrevious("abc abc", "abc", 1, Wrap));
    }

    [Fact]
    public void FindPrevious_from_start_wraps_to_last_match()
    {
        Assert.Equal(new SearchMatch(4, 3, true), search.FindPrevious("abc abc", "abc", 0, Wrap));
    }

    [Fact]
    public void FindPrevious_from_start_without_wrap_returns_null()
    {
        Assert.Null(search.FindPrevious("abc abc", "abc", 0, NoWrap));
    }

    [Fact]
    public void FindPrevious_from_end_without_match_returns_null()
    {
        Assert.Null(search.FindPrevious("abc", "x", 3, Wrap));
    }

    [Fact]
    public void FindPrevious_wraps_when_only_match_is_after_offset()
    {
        Assert.Equal(new SearchMatch(3, 3, true), search.FindPrevious("xx abc", "abc", 1, Wrap));
        Assert.Null(search.FindPrevious("xx abc", "abc", 1, NoWrap));
    }

    [Fact]
    public void FindPrevious_is_case_insensitive_when_requested()
    {
        Assert.Equal(new SearchMatch(4, 3, false), search.FindPrevious("abc ABC", "abc", 7, Wrap));
        Assert.Equal(new SearchMatch(0, 3, false), search.FindPrevious("abc ABC", "abc", 7, CaseWrap));
    }

    [Fact]
    public void FindPrevious_clamps_out_of_range_offsets()
    {
        Assert.Equal(new SearchMatch(4, 3, false), search.FindPrevious("abc abc", "abc", 999, NoWrap));
        Assert.Equal(new SearchMatch(4, 3, true), search.FindPrevious("abc abc", "abc", -1, Wrap));
    }

    // ---------------- Case & Unicode ----------------

    [Fact]
    public void Case_insensitive_unicode_matches()
    {
        Assert.Equal(new SearchMatch(1, 3, false), search.FindNext("xäbcx", "ÄBC", 0, Wrap));
        Assert.Null(search.FindNext("xäbcx", "ÄBC", 0, CaseWrap));
        Assert.Equal(2, search.CountMatches("Straße STRASSE straße", "STRAßE", false));
        Assert.Equal(1, search.CountMatches("привет, ПРИВЕТ", "привет", true));
        Assert.Equal(2, search.CountMatches("привет, ПРИВЕТ", "привет", false));
        Assert.Equal(new SearchMatch(4, 4, false), search.FindNext("abc ΑΒΓΔ", "αβγδ", 0, Wrap));
    }

    [Fact]
    public void Matches_are_ordinal_not_linguistic()
    {
        // Precomposed é vs e + combining acute are different code units: no match.
        Assert.Null(search.FindNext("caf\u00E9", "cafe\u0301", 0, Wrap));
        // "ß" is not expanded to "ss".
        Assert.Equal(0, search.CountMatches("strasse", "straß", false));
    }

    [Fact]
    public void Surrogate_pairs_are_found_as_whole_units()
    {
        Assert.Equal(new SearchMatch(3, 2, false), search.FindNext("a b😀c", "😀", 0, Wrap));
        Assert.Equal(new SearchMatch(3, 2, false), search.FindPrevious("a b😀c", "😀", 6, Wrap));
    }

    [Theory]
    [InlineData(".*[]()")]
    [InlineData("^$")]
    [InlineData("a+b?")]
    [InlineData(@"\d{3}")]
    [InlineData("|")]
    public void Regex_metacharacters_are_literal(string query)
    {
        var text = "before " + query + " after";
        Assert.Equal(new SearchMatch(7, query.Length, false), search.FindNext(text, query, 0, Wrap));
        Assert.Equal(1, search.CountMatches(text, query, true));
        Assert.Null(search.FindNext("abc 123 aab", query, 0, Wrap));
    }

    [Fact]
    public void Multiline_queries_match_across_lf()
    {
        var text = "line1\nline2\nline3";
        Assert.Equal(new SearchMatch(4, 3, false), search.FindNext(text, "1\nl", 0, Wrap));
        Assert.Equal(2, search.CountMatches(text, "\n", true));
        Assert.Equal(new SearchMatch(10, 3, false), search.FindPrevious(text, "2\nl", text.Length, Wrap));
        var replaced = search.ReplaceAll(text, "\n", " | ", true);
        Assert.Equal("line1 | line2 | line3", Apply(text, replaced));
    }

    // ---------------- Counting & ordinals ----------------

    [Theory]
    [InlineData("aaaa", "aa", 2)]
    [InlineData("aaa", "aa", 1)]
    [InlineData("aaaaa", "aa", 2)]
    [InlineData("abababa", "aba", 2)]
    [InlineData("abc", "abc", 1)]
    [InlineData("ABCabc", "abc", 2)]
    public void CountMatches_is_non_overlapping(string text, string query, int expected)
    {
        Assert.Equal(expected, search.CountMatches(text, query, false));
    }

    [Fact]
    public void MatchOrdinal_counts_non_overlapping_matches()
    {
        Assert.Equal(1, search.MatchOrdinal("aaaa", "aa", 0, true));
        Assert.Equal(2, search.MatchOrdinal("aaaa", "aa", 2, true));
        Assert.Equal(1, search.MatchOrdinal("aaaa", "aa", 1, true)); // overlapping match
        Assert.Equal(3, search.MatchOrdinal("x x X x", "x", 4, false));
        Assert.Equal(3, search.MatchOrdinal("x x X x", "x", 6, true));
    }

    [Fact]
    public void IsMatch_checks_exact_selection()
    {
        Assert.True(search.IsMatch("hello world", 6, 11, "world", true));
        Assert.True(search.IsMatch("hello WORLD", 6, 11, "world", false));
        Assert.False(search.IsMatch("hello WORLD", 6, 11, "world", true));
        Assert.False(search.IsMatch("hello world", 6, 10, "world", true));
        Assert.False(search.IsMatch("hello world", 7, 12, "world", true));
        Assert.False(search.IsMatch("hello world", -1, 4, "world", true));
    }

    // ---------------- ReplaceAll ----------------

    [Fact]
    public void ReplaceAll_returns_only_the_changed_segment()
    {
        var result = search.ReplaceAll("keep foo mid foo tail", "foo", "bar", true);
        Assert.Equal(new ReplaceAllResult(2, 5, 16, "bar mid bar"), result);
    }

    [Fact]
    public void ReplaceAll_without_match_returns_zero()
    {
        Assert.Equal(new ReplaceAllResult(0, 0, 0, ""), search.ReplaceAll("abc", "x", "y", true));
    }

    public static IEnumerable<object[]> ReplaceCases() =>
    [
        ["the cat sat on the mat", "the", "a", true],
        ["The cat THE dog the", "the", "a", false],
        ["aaaa", "aa", "b", true],
        ["aaa", "a", "aa", true],        // replacement contains the query
        ["aXbXc", "X", "", true],        // deletion
        ["x", "x", "y", true],           // whole text
        ["äÄä", "ä", "o", false],
        ["l1\nl2\nl3", "\n", "\r\n", true],
        ["😀a😀", "😀", "☺", true],
        [".*.*", ".*", "+", true],
    ];

    [Theory]
    [MemberData(nameof(ReplaceCases))]
    public void ReplaceAll_segment_reproduces_string_replace(string text, string query, string replacement, bool matchCase)
    {
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var result = search.ReplaceAll(text, query, replacement, matchCase);
        Assert.Equal(text.Replace(query, replacement, comparison), Apply(text, result));
        Assert.Equal(search.CountMatches(text, query, matchCase), result.Count);
    }

    // ---------------- Randomized reference comparison ----------------

    [Fact]
    public void Randomized_search_matches_brute_force_reference()
    {
        var random = new Random(4242);
        const string alphabet = "aAbB\näÄ";
        for (var iteration = 0; iteration < 2000; iteration++)
        {
            var text = RandomString(random, alphabet, random.Next(0, 25));
            var query = RandomString(random, alphabet, random.Next(1, 4));
            var options = new SearchOptions(random.Next(2) == 0, random.Next(2) == 0);
            var offset = random.Next(-1, text.Length + 2);

            Assert.Equal(ReferenceNext(text, query, offset, options), search.FindNext(text, query, offset, options));
            Assert.Equal(ReferencePrevious(text, query, offset, options), search.FindPrevious(text, query, offset, options));

            var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var replaced = search.ReplaceAll(text, query, "#", options.MatchCase);
            Assert.Equal(text.Replace(query, "#", comparison), Apply(text, replaced));
        }
    }

    private static string RandomString(Random random, string alphabet, int length) =>
        new(Enumerable.Range(0, length).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray());

    private static bool MatchesAt(string text, string query, int i, bool matchCase) =>
        string.Compare(text, i, query, 0, query.Length, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) == 0;

    private static SearchMatch? ReferenceNext(string text, string query, int from, SearchOptions o)
    {
        from = Math.Clamp(from, 0, text.Length);
        for (var i = from; i + query.Length <= text.Length; i++)
            if (MatchesAt(text, query, i, o.MatchCase)) return new SearchMatch(i, query.Length, false);
        if (!o.WrapAround || from == 0) return null;
        for (var i = 0; i + query.Length <= text.Length; i++)
            if (MatchesAt(text, query, i, o.MatchCase)) return new SearchMatch(i, query.Length, true);
        return null;
    }

    private static SearchMatch? ReferencePrevious(string text, string query, int before, SearchOptions o)
    {
        before = Math.Clamp(before, 0, text.Length);
        for (var i = Math.Min(before - 1, text.Length - query.Length); i >= 0; i--)
            if (MatchesAt(text, query, i, o.MatchCase)) return new SearchMatch(i, query.Length, false);
        if (!o.WrapAround) return null;
        for (var i = text.Length - query.Length; i >= before; i--)
            if (MatchesAt(text, query, i, o.MatchCase)) return new SearchMatch(i, query.Length, true);
        return null;
    }

    private static string Apply(string text, ReplaceAllResult r) =>
        r.Count == 0 ? text : text[..r.SegmentStart] + r.Replacement + text[r.SegmentEnd..];

    // ---------------- Line navigation ----------------

    [Theory]
    [InlineData("", 1)]
    [InlineData("a", 1)]
    [InlineData("a\n", 2)]
    [InlineData("a\nb", 2)]
    [InlineData("\n", 2)]
    [InlineData("\n\n", 3)]
    [InlineData("a\u2028b", 1)]
    public void CountLines(string text, int expected)
    {
        Assert.Equal(expected, search.CountLines(text));
    }

    [Theory]
    [InlineData("a\nbc\n", 1, 0)]
    [InlineData("a\nbc\n", 2, 2)]
    [InlineData("a\nbc\n", 3, 5)] // empty last line after trailing newline
    [InlineData("a\nbc\n", 4, -1)]
    [InlineData("a\nbc\n", 0, -1)]
    [InlineData("a\nbc\n", -3, -1)]
    [InlineData("", 1, 0)]
    [InlineData("", 2, -1)]
    [InlineData("\n\n", 3, 2)]
    public void GetLineStart(string text, int line, int expected)
    {
        Assert.Equal(expected, search.GetLineStart(text, line));
    }

    [Theory]
    [InlineData("ab\ncd", 0, 1, 1)]
    [InlineData("ab\ncd", 2, 1, 3)]  // end of first line (before LF)
    [InlineData("ab\ncd", 3, 2, 1)]  // start of second line
    [InlineData("ab\ncd", 5, 2, 3)]  // end of text
    [InlineData("ab\ncd", -5, 1, 1)] // clamped
    [InlineData("ab\ncd", 99, 2, 3)] // clamped
    [InlineData("", 0, 1, 1)]
    [InlineData("a\n", 2, 2, 1)]
    [InlineData("\n\n\n", 3, 4, 1)]
    public void GetPosition(string text, int index, int line, int column)
    {
        Assert.Equal((line, column), search.GetPosition(text, index));
    }

    [Fact]
    public void GetLineStart_and_GetPosition_agree_for_every_line()
    {
        var text = "first\n\nthird line\n😀 fourth\n";
        var lines = search.CountLines(text);
        Assert.Equal(5, lines);
        for (var line = 1; line <= lines; line++)
        {
            var start = search.GetLineStart(text, line);
            Assert.Equal((line, 1), search.GetPosition(text, start));
        }

        Assert.Equal(-1, search.GetLineStart(text, lines + 1));
    }
}
