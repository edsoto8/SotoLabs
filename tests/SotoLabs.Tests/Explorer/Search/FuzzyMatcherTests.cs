using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

public class FuzzyMatcherTests
{
    [Fact]
    public void Tiers_rank_exact_over_prefix_over_word_substring_over_substring_over_fuzzy()
    {
        var exact = FuzzyMatcher.Score("readme", "README");
        var prefix = FuzzyMatcher.Score("read", "README.md");
        var word = FuzzyMatcher.Score("me", "read-me.txt");
        var sub = FuzzyMatcher.Score("adm", "README.md");
        var fuzzy = FuzzyMatcher.Score("rdm", "README.md");

        Assert.Equal(FuzzyMatcher.Exact, exact);
        Assert.InRange(prefix, FuzzyMatcher.Prefix, FuzzyMatcher.Prefix + 100);
        Assert.InRange(word, FuzzyMatcher.WordSubstring, FuzzyMatcher.WordSubstring + 100);
        Assert.InRange(sub, FuzzyMatcher.Substring, FuzzyMatcher.Substring + 100);
        Assert.InRange(fuzzy, 1, FuzzyMatcher.Substring - 1);
        Assert.True(exact > prefix && prefix > word && word > sub && sub > fuzzy);
    }

    [Fact]
    public void Prefix_prefers_targets_the_token_covers_more_of()
    {
        Assert.True(FuzzyMatcher.Score("readme", "readme.md") > FuzzyMatcher.Score("readme", "readme-old-backup-2019.md"));
    }

    [Fact]
    public void Matches_toggle_preview_with_two_tokens()
    {
        var ranges = new List<MatchRange>();
        var score = FuzzyMatcher.ScoreAll(FuzzyMatcher.Tokenize("tog pre"), "Toggle Preview", "toggle preview", true, ranges);
        Assert.True(score > 0);
        Assert.Equal([new MatchRange(0, 3), new MatchRange(7, 3)], ranges);
    }

    [Fact]
    public void Matches_subsequence_at_word_starts()
    {
        var ranges = new List<MatchRange>();
        var score = FuzzyMatcher.Score("prgcs", "Program.cs", "program.cs", true, ranges);
        Assert.True(score > 0);
        FuzzyMatcher.Normalize(ranges);
        // p,r at start; g; then c,s after the dot.
        Assert.Contains(new MatchRange(8, 2), ranges);
        Assert.Equal(0, ranges[0].Start);
    }

    [Theory]
    [InlineData("xyz", "Program.cs")]
    [InlineData("csp", "Program.cs")] // order matters
    [InlineData("programz", "Program.cs")]
    [InlineData("toolong-token-here", "short")]
    public void No_false_positives(string token, string target)
    {
        Assert.Equal(0, FuzzyMatcher.Score(token, target));
    }

    [Fact]
    public void Non_fuzzy_mode_rejects_subsequences()
    {
        Assert.Equal(0, FuzzyMatcher.Score("prgcs", "Program.cs", fuzzy: false));
        Assert.True(FuzzyMatcher.Score("gram", "Program.cs", fuzzy: false) > 0);
    }

    [Fact]
    public void Empty_token_matches_everything_with_minimal_score()
    {
        Assert.Equal(1, FuzzyMatcher.Score("", "anything", "anything", true));
    }

    [Fact]
    public void ScoreAll_requires_every_token()
    {
        Assert.Equal(0, FuzzyMatcher.ScoreAll(["tog", "zzz"], "Toggle Preview", "toggle preview", true));
    }

    [Theory]
    [InlineData("FileEntry", 4, true)]   // camel hump
    [InlineData("file_entry", 5, true)]  // after underscore
    [InlineData("file.cs", 5, true)]     // after dot
    [InlineData("v2beta", 2, true)]      // digit → letter
    [InlineData("hello", 2, false)]
    public void Word_starts(string s, int i, bool expected)
    {
        Assert.Equal(expected, FuzzyMatcher.IsWordStart(s, i));
    }

    [Fact]
    public void Word_substring_beats_first_raw_occurrence()
    {
        var ranges = new List<MatchRange>();
        // "pre" occurs inside "Compress" first, but "Preview" starts a word.
        FuzzyMatcher.Score("pre", "CompressPreview", "compresspreview", true, ranges);
        Assert.Equal(new MatchRange(8, 3), ranges.Single());
    }

    [Fact]
    public void Normalize_merges_overlapping_and_touching_ranges()
    {
        var ranges = new List<MatchRange> { new(5, 2), new(0, 3), new(2, 2), new(7, 1) };
        FuzzyMatcher.Normalize(ranges);
        Assert.Equal([new MatchRange(0, 4), new MatchRange(5, 3)], ranges);
    }

    [Fact]
    public void Tokenize_lowercases_and_splits_whitespace()
    {
        Assert.Equal(["sql", "settlement"], FuzzyMatcher.Tokenize("  SQL\tSettlement "));
        Assert.Empty(FuzzyMatcher.Tokenize("   "));
    }
}
