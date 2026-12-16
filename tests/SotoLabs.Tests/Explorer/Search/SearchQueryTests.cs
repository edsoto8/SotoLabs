using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Search;

public class SearchQueryTests
{
    // Wednesday 2026-12-16 15:30 at UTC-05:00.
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 15, 30, 0, TimeSpan.FromHours(-5));

    private static FileEntry File(string path, long size = 100, DateTimeOffset? modified = null)
    {
        var e = new FileEntry("r", EntryPath.Parent(path), EntryPath.Name(path), false)
        {
            Size = size,
            ModifiedMs = (modified ?? Now.AddDays(-1)).ToUnixTimeMilliseconds(),
        };
        return e;
    }

    private static FileEntry Folder(string path) => new("r", EntryPath.Parent(path), EntryPath.Name(path), true);

    private static bool Matches(string query, FileEntry e) => SearchQuery.Parse(query, Now).Evaluate(e) > 0;

    [Fact]
    public void Empty_query_matches_everything()
    {
        var q = SearchQuery.Parse("  ", Now);
        Assert.True(q.IsEmpty);
        Assert.True(q.Evaluate(File("a.txt")) > 0);
    }

    [Theory]
    [InlineData("ext:pdf", "docs/invoice.pdf", true)]
    [InlineData("ext:.PDF", "docs/invoice.pdf", true)]
    [InlineData("ext:cs,ts", "src/app.ts", true)]
    [InlineData("ext:cs", "src/app.ts", false)]
    [InlineData("-ext:log", "logs/app.log", false)]
    [InlineData("-ext:log", "logs/app.txt", true)]
    [InlineData("name:invoice", "a/invoice-2024.pdf", true)]
    [InlineData("name:inv*.pdf", "a/invoice-2024.pdf", true)]
    [InlineData("name:inv*.doc", "a/invoice-2024.pdf", false)]
    [InlineData("name:invoice-202?.pdf", "a/invoice-2024.pdf", true)]
    [InlineData("path:projects", "Projects/SotoLabs/readme.md", true)]
    [InlineData("path:projects\\sotolabs", "Projects/SotoLabs/readme.md", true)]
    [InlineData("path:other", "Projects/SotoLabs/readme.md", false)]
    [InlineData("-path:node_modules", "web/node_modules/x/index.js", false)]
    public void Operators_on_files(string query, string path, bool expected)
    {
        Assert.Equal(expected, Matches(query, File(path)));
    }

    [Fact]
    public void Combines_operators_with_terms()
    {
        var q = SearchQuery.Parse("ext:cs path:services settlement", Now);
        Assert.True(q.Evaluate(File("src/Services/SettlementService.cs")) > 0);
        Assert.Equal(0, q.Evaluate(File("src/Services/SettlementService.ts")));
        Assert.Equal(0, q.Evaluate(File("src/Models/SettlementService.cs")));
        Assert.Equal(0, q.Evaluate(File("src/Services/Payments.cs")));
    }

    [Theory]
    [InlineData("type:folder", true, false)]
    [InlineData("type:file", false, true)]
    [InlineData("type:code", false, true)]
    [InlineData("type:image", false, false)]
    [InlineData("-type:file", true, false)]
    public void Type_operator(string query, bool folderMatches, bool csMatches)
    {
        Assert.Equal(folderMatches, Matches(query, Folder("src/Services")));
        Assert.Equal(csMatches, Matches(query, File("src/a.cs")));
    }

    [Fact]
    public void Unknown_type_is_an_error()
    {
        var q = SearchQuery.Parse("type:spaceship", Now);
        Assert.Single(q.Errors);
    }

    [Theory]
    [InlineData("10MB", 10L * 1024 * 1024)]
    [InlineData("1.5 GB", (long)(1.5 * 1024 * 1024 * 1024))]
    [InlineData("100k", 100 * 1024)]
    [InlineData("100KB", 100 * 1024)]
    [InlineData("512", 512)]
    [InlineData("2tb", 2L * 1024 * 1024 * 1024 * 1024)]
    public void Parses_sizes(string text, long bytes)
    {
        Assert.True(SearchQuery.TryParseSize(text, out var parsed));
        Assert.Equal(bytes, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("MB")]
    [InlineData("10XB")]
    public void Rejects_bad_sizes(string text)
    {
        Assert.False(SearchQuery.TryParseSize(text, out _));
    }

    [Theory]
    [InlineData("size:>10MB", 11L * 1024 * 1024, true)]
    [InlineData("size:>10MB", 10L * 1024 * 1024, false)]
    [InlineData("size:>=10MB", 10L * 1024 * 1024, true)]
    [InlineData("size:<100KB", 99 * 1024, true)]
    [InlineData("size:<100KB", 100 * 1024, false)]
    [InlineData("size:<=100KB", 100 * 1024, true)]
    [InlineData("size:1MB..2MB", 1536 * 1024, true)]
    [InlineData("size:1MB..2MB", 3L * 1024 * 1024, false)]
    [InlineData("size:empty", 0, true)]
    [InlineData("size:empty", 1, false)]
    [InlineData("size:512", 512, true)]
    public void Size_filters(string query, long size, bool expected)
    {
        Assert.Equal(expected, Matches(query, File("a.bin", size)));
    }

    [Fact]
    public void Size_filters_exclude_folders_and_files_without_metadata()
    {
        Assert.False(Matches("size:>0", Folder("dir")));
        var unknown = new FileEntry("r", "", "a.bin", false);
        Assert.False(Matches("size:>0", unknown));
        Assert.True(SearchQuery.Parse("size:>0").NeedsMetadata);
    }

    [Fact]
    public void Bad_size_reports_error_and_is_ignored()
    {
        var q = SearchQuery.Parse("size:>lots report", Now);
        Assert.Single(q.Errors);
        Assert.Null(q.MinSize);
        Assert.True(q.Evaluate(File("report.txt")) > 0);
    }

    [Theory]
    [InlineData("modified:today", 0, true)]
    [InlineData("modified:today", 1, false)]
    [InlineData("modified:yesterday", 1, true)]
    [InlineData("modified:yesterday", 0, false)]
    [InlineData("modified:last7days", 6, true)]
    [InlineData("modified:last7days", 7, false)]
    [InlineData("modified:thisweek", 2, true)]   // Monday 14th
    [InlineData("modified:thisweek", 3, false)]  // Sunday 13th
    [InlineData("modified:lastweek", 3, true)]
    [InlineData("modified:lastweek", 10, false)] // Sunday 6th
    [InlineData("modified:thismonth", 15, true)]
    [InlineData("modified:thismonth", 16, false)]
    [InlineData("modified:thisyear", 300, true)]
    [InlineData("modified:2026-12", 10, true)]
    [InlineData("modified:2026-11", 10, false)]
    [InlineData("modified:2026", 100, true)]
    [InlineData("modified:2026-12-15", 1, true)]
    [InlineData("modified:>2026-12-14", 1, true)]
    [InlineData("modified:>2026-12-14", 2, false)]
    [InlineData("modified:>=2026-12-14", 2, true)]
    [InlineData("modified:<2026-12-14", 3, true)]
    [InlineData("modified:<2026-12-14", 2, false)]
    [InlineData("modified:<=2026-12-14", 2, true)]
    [InlineData("modified:2026-12-01..2026-12-10", 10, true)]
    [InlineData("modified:2026-12-01..2026-12-10", 3, false)]
    public void Date_filters(string query, int daysAgo, bool expected)
    {
        // Noon local time, daysAgo days back.
        var noon = new DateTimeOffset(Now.Year, Now.Month, Now.Day, 12, 0, 0, Now.Offset).AddDays(-daysAgo);
        Assert.Equal(expected, Matches(query, File("a.txt", modified: noon)));
    }

    [Fact]
    public void Last_hours()
    {
        Assert.True(Matches("modified:last2hours", File("a", modified: Now.AddMinutes(-90))));
        Assert.False(Matches("modified:last2hours", File("a", modified: Now.AddHours(-3))));
    }

    [Theory]
    [InlineData("modified:someday")]
    [InlineData("modified:2026-13")]
    [InlineData("modified:>nope")]
    [InlineData("size:")]
    [InlineData("-size:>1MB")]
    public void Bad_values_report_errors(string query)
    {
        Assert.NotEmpty(SearchQuery.Parse(query, Now).Errors);
    }

    [Fact]
    public void Unknown_operators_are_plain_text()
    {
        var q = SearchQuery.Parse("foo:bar", Now);
        Assert.Empty(q.Errors);
        Assert.Equal(["foo:bar"], q.Terms);
        Assert.True(q.Evaluate(File("notes/foo:bar.txt")) > 0);
    }

    [Fact]
    public void Operators_are_case_insensitive()
    {
        Assert.True(Matches("EXT:PDF", File("a.pdf")));
    }

    [Fact]
    public void Quoted_phrases_are_exact_substrings()
    {
        var q = SearchQuery.Parse("\"annual report\"", Now);
        Assert.Equal(["annual report"], q.Phrases);
        Assert.True(q.Evaluate(File("docs/Annual Report 2024.pdf")) > 0);
        Assert.Equal(0, q.Evaluate(File("docs/annual-report.pdf")));
    }

    [Fact]
    public void Quoted_operator_values()
    {
        var q = SearchQuery.Parse("path:\"my docs\"", Now);
        Assert.Equal(["my docs"], q.PathFragments);
        Assert.True(q.Evaluate(File("My Docs/a.txt")) > 0);
    }

    [Fact]
    public void Negated_terms_and_phrases_exclude()
    {
        Assert.False(Matches("report -draft", File("report-draft.docx")));
        Assert.True(Matches("report -draft", File("report-final.docx")));
        Assert.False(Matches("-\"old copy\"", File("x old copy.txt")));
    }

    [Fact]
    public void Terms_fall_back_to_folder_names_in_the_path()
    {
        var ranges = new List<MatchRange>();
        var q = SearchQuery.Parse("proj sotolab", Now);
        var e = File("Projects/SotoLabs/src/Program.cs");
        Assert.True(q.Evaluate(e, ranges) > 0);
        Assert.Empty(ranges); // matched in the path, not the name
        Assert.Equal(0, q.Evaluate(File("Other/readme.md")));
    }

    [Fact]
    public void Name_matches_score_higher_than_path_matches()
    {
        var q = SearchQuery.Parse("sotolabs", Now);
        Assert.True(q.Evaluate(File("x/SotoLabs.slnx")) > q.Evaluate(File("SotoLabs/readme.md")));
    }

    [Fact]
    public void Name_ranges_are_reported()
    {
        var ranges = new List<MatchRange>();
        SearchQuery.Parse("program cs", Now).Evaluate(File("src/Program.cs"), ranges);
        Assert.Equal([new MatchRange(0, 7), new MatchRange(8, 2)], ranges);
    }

    [Fact]
    public void Fuzzy_can_be_disabled()
    {
        Assert.True(SearchQuery.Parse("prgcs", Now).Evaluate(File("Program.cs")) > 0);
        Assert.Equal(0, SearchQuery.Parse("prgcs", Now, fuzzy: false).Evaluate(File("Program.cs")));
    }

    [Fact]
    public void Ext_filter_excludes_folders_and_negated_ext_keeps_them()
    {
        Assert.False(Matches("ext:cs", Folder("x.cs")));
        Assert.True(Matches("-ext:cs", Folder("x.cs")));
    }

    [Theory]
    [InlineData("*.cs", "program.cs", true)]
    [InlineData("*.cs", "program.csx", false)]
    [InlineData("p*m.c?", "program.cs", true)]
    [InlineData("gram", "program.cs", true)]
    [InlineData("**a**", "a", true)]
    [InlineData("a*b*c", "axxbyyc", true)]
    [InlineData("a*b*c", "axxbyy", false)]
    public void Wildcards(string pattern, string text, bool expected)
    {
        Assert.Equal(expected, Wildcard.IsMatch(pattern, text));
    }
}
