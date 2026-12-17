using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Search.SearchFixtures;

namespace SotoLabs.Tests.Explorer.Search;

public class FileSearchServiceTests
{
    private readonly InMemoryFileSystem fs = Workspace();
    private readonly InMemoryIndexStore store = new();
    private readonly FileIndexService index;
    private readonly FileSearchService search;

    public FileSearchServiceTests()
    {
        index = new FileIndexService(fs, store);
        search = new FileSearchService(fs, index);
    }

    private static readonly string[] Exclusions = ["node_modules", ".git"];

    private Task<SearchRun> Run(string query, SearchScope scope = SearchScope.AllLocations, string baseRoot = "", string basePath = "",
        IReadOnlyList<MountedLocation>? roots = null, bool content = false, ContentOptions? contentOptions = null, int limit = 5000,
        IReadOnlyCollection<string>? exclusions = null, bool useIndex = true) =>
        RunAsync(search, new SearchRequest
        {
            Query = query,
            Scope = scope,
            BaseRootId = baseRoot,
            BasePath = basePath,
            Roots = roots ?? [Root("dev"), Root("docs")],
            Exclusions = exclusions ?? [],
            Content = content,
            ContentOptions = contentOptions ?? new ContentOptions(),
            ResultLimit = limit,
            UseIndex = useIndex,
        });

    [Fact]
    public async Task Live_search_across_locations_is_complete_and_ranked()
    {
        var run = await Run("settlement");
        Assert.Equal(SearchStatus.Complete, run.Status);
        Assert.Equal(["SettlementService.cs", "settlement_report.sql"], run.Results.Take(2).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.All(run.Coverage, c => Assert.Equal("live", c.Method));
        Assert.True(run.Coverage.All(c => c.Complete));
        Assert.True(run.Scanned > 10);
        Assert.NotNull(run.FinishedAt);
        // Best first.
        var scores = run.Results.Select(e => run.Scores[e]).ToList();
        Assert.Equal(scores.OrderByDescending(s => s), scores);
    }

    [Fact]
    public async Task Exact_names_rank_first()
    {
        var run = await Run("payments.cs");
        Assert.Equal("Payments.cs", run.Results[0].Name);
    }

    [Fact]
    public async Task Subtree_scope_only_searches_below_the_base()
    {
        var run = await Run("cs", SearchScope.Subtree, "dev", "Projects/SotoLabs/src/Services");
        Assert.Equal(["Payments.cs", "SettlementService.cs"], run.Results.Select(e => e.Name).Order());
        Assert.Single(run.Coverage);
    }

    [Fact]
    public async Task Operators_and_terms_combine()
    {
        var run = await Run("ext:cs path:services settlement");
        Assert.Equal("SettlementService.cs", Assert.Single(run.Results).Name);
        var large = await Run("size:>10MB");
        Assert.Equal("beach.jpg", Assert.Single(large.Results).Name);
    }

    [Fact]
    public async Task Exclusions_skip_folders_and_mark_results_partial()
    {
        var run = await Run("index", exclusions: Exclusions);
        Assert.Empty(run.Results);
        Assert.Equal(SearchStatus.Partial, run.Status);
        var dev = run.Coverage.Single(c => c.RootId == "dev");
        Assert.Equal(1, dev.Excluded);
        Assert.Contains("excluded", dev.Note);
        Assert.False(dev.Complete);

        var without = await Run("index");
        Assert.Equal("index.js", Assert.Single(without.Results).Name);
    }

    [Fact]
    public async Task Unreadable_folders_make_results_partial()
    {
        fs.Deny("dev", "Scripts");
        var run = await Run("sql");
        Assert.Equal(SearchStatus.Partial, run.Status);
        Assert.DoesNotContain(run.Results, e => e.Extension == "sql");
        Assert.Contains(run.Errors, e => e.Contains("Scripts"));
        Assert.Equal(1, run.Coverage.Single(c => c.RootId == "dev").Errors);
    }

    [Fact]
    public async Task Disconnected_locations_are_reported_as_skipped()
    {
        var run = await Run("invoice", roots: [Root("dev"), Root("docs", MountStatus.NeedsPermission)]);
        Assert.Empty(run.Results);
        Assert.Equal(SearchStatus.Partial, run.Status);
        var docs = run.Coverage.Single(c => c.RootId == "docs");
        Assert.Equal("skipped", docs.Method);
        Assert.Contains("not searched", docs.Note);
        Assert.Equal(0, docs.Scanned);
    }

    [Fact]
    public async Task Current_folder_scope_filters_given_items_only()
    {
        var listing = await fs.ListAsync("dev", "Scripts");
        await fs.LoadMetadataAsync(listing, 0, 100);
        var run = await RunAsync(search, new SearchRequest
        {
            Query = "settle",
            Scope = SearchScope.CurrentFolder,
            BaseRootId = "dev",
            BasePath = "Scripts",
            CurrentItems = listing.Entries,
            Roots = [Root("dev")],
        });
        Assert.Equal("settlement_report.sql", Assert.Single(run.Results).Name);
        Assert.Equal("listing", Assert.Single(run.Coverage).Method);
        Assert.Equal(SearchStatus.Complete, run.Status);
    }

    [Fact]
    public async Task Result_limit_stops_and_marks_partial()
    {
        var run = await Run("type:file", limit: 3);
        Assert.Equal(3, run.Results.Count);
        Assert.True(run.LimitReached);
        Assert.Equal(SearchStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Cancelling_reports_cancelled()
    {
        var gated = new GatedFileSystem(fs);
        var service = new FileSearchService(gated, index);
        var run = service.Start(new SearchRequest { Query = "a", Scope = SearchScope.AllLocations, Roots = [Root("dev")] });
        FileSearchService.Cancel(run);
        gated.Release();
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SearchStatus.Cancelled, run.Status);
        Assert.False(run.IsRunning);
    }

    [Fact]
    public async Task Changed_is_raised_at_least_once_at_the_end()
    {
        var gated = new GatedFileSystem(fs);
        var run = new FileSearchService(gated, index).Start(new SearchRequest { Query = "cs", Scope = SearchScope.AllLocations, Roots = [Root("dev")] });
        var raised = 0;
        run.Changed += () => raised++;
        gated.Release();
        await run.Completion;
        Assert.True(raised >= 1);
    }

    [Fact]
    public async Task Uses_the_index_when_available_and_reports_it()
    {
        await index.StartBuild("dev", new IndexBuildOptions { Exclusions = Exclusions }).Completion;
        var run = await Run("settlement", roots: [Root("dev")]);
        var coverage = Assert.Single(run.Coverage);
        Assert.Equal("index", coverage.Method);
        Assert.NotNull(coverage.IndexBuiltAt);
        Assert.Contains(run.Results, e => e.Name == "SettlementService.cs");
        // The index skipped node_modules, so its coverage is honest about it.
        Assert.False(coverage.Complete);
        Assert.Contains("excluded", coverage.Note);
        Assert.Equal(SearchStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Index_search_respects_subtree_base()
    {
        await index.StartBuild("dev", new IndexBuildOptions { Exclusions = [] }).Completion;
        var run = await Run("cs", SearchScope.Subtree, "dev", "Projects/SotoLabs/src/Services", roots: [Root("dev")]);
        Assert.Equal("index", run.Coverage[0].Method);
        Assert.Equal(["Payments.cs", "SettlementService.cs"], run.Results.Select(e => e.Name).Order());
        Assert.Equal(SearchStatus.Complete, run.Status);
    }

    [Fact]
    public async Task Base_inside_an_excluded_folder_is_scanned_live()
    {
        await index.StartBuild("dev", new IndexBuildOptions { Exclusions = Exclusions }).Completion;
        var run = await Run("index", SearchScope.Subtree, "dev", "web/node_modules", roots: [Root("dev")]);
        Assert.Equal("live", run.Coverage[0].Method);
        Assert.Equal("index.js", Assert.Single(run.Results).Name);
    }

    [Fact]
    public async Task Index_can_be_bypassed()
    {
        await index.StartBuild("dev").Completion;
        var run = await Run("cs", roots: [Root("dev")], useIndex: false);
        Assert.Equal("live", run.Coverage[0].Method);
    }

    [Fact]
    public async Task Stale_index_is_noted()
    {
        await index.StartBuild("dev", new IndexBuildOptions { Exclusions = [] }).Completion;
        index.Now = () => DateTimeOffset.UtcNow.AddDays(3).ToUnixTimeMilliseconds();
        var run = await Run("cs", roots: [Root("dev")]);
        Assert.Contains("out of date", run.Coverage[0].Note);
    }

    [Fact]
    public async Task Query_errors_are_reported()
    {
        var run = await Run("size:>lots readme");
        Assert.NotEmpty(run.Errors);
        Assert.NotEmpty(run.Results);
    }

    // ---- content search --------------------------------------------------------------------

    [Fact]
    public async Task Content_search_finds_lines_with_numbers()
    {
        var run = await Run("TODO", content: true, roots: [Root("dev")]);
        Assert.Equal(["Program.cs", "SettlementService.cs"], run.Results.Select(e => e.Name).Order());
        var program = run.Results.Single(e => e.Name == "Program.cs");
        var match = Assert.Single(run.Matches[program]);
        Assert.Equal(2, match.Line);
        Assert.Equal("// TODO: settle", match.Snippet);
        Assert.Equal(3, match.MatchStart);
        Assert.True(run.FilesRead > 0);
        Assert.Equal(SearchStatus.Complete, run.Status);
    }

    [Fact]
    public async Task Content_search_operators_filter_candidate_files()
    {
        var run = await Run("ext:sql settlement", content: true, roots: [Root("dev")]);
        Assert.Equal("settlement_report.sql", Assert.Single(run.Results).Name);
    }

    [Fact]
    public async Task Content_search_case_and_whole_word()
    {
        var insensitive = await Run("select", content: true, roots: [Root("dev")]);
        Assert.Equal(2, run(insensitive).Count);
        var cased = await Run("select", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { MatchCase = true });
        Assert.Equal(2, cased.Matches[cased.Results.Single()].Single().Line);

        var word = await Run("Settle", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { WholeWord = true });
        Assert.Equal("Program.cs", Assert.Single(word.Results).Name);

        static List<ContentMatch> run(SearchRun r) => r.Matches[r.Results.Single()];
    }

    [Fact]
    public async Task Content_search_regex()
    {
        var run = await Run("x", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { Regex = true, Pattern = @"class\s+\w+Service" });
        Assert.Equal("SettlementService.cs", Assert.Single(run.Results).Name);
    }

    [Fact]
    public async Task Invalid_regex_fails_with_message()
    {
        var run = await Run("x", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { Regex = true, Pattern = "(unclosed" });
        Assert.Equal(SearchStatus.Failed, run.Status);
        Assert.Contains(run.Errors, e => e.Contains("Invalid regular expression"));
    }

    [Fact]
    public async Task Content_search_skips_binary_and_non_text_files()
    {
        fs.AddBinary("dev", "Scripts/data.txt", [0x54, 0x4F, 0x44, 0x4F, 0, 1, 2]); // "TODO\0..."
        var run = await Run("TODO", content: true, roots: [Root("dev")]);
        Assert.DoesNotContain(run.Results, e => e.Name == "data.txt");
        Assert.DoesNotContain(run.Results, e => e.Extension == "pdf");
    }

    [Fact]
    public async Task Content_search_skips_files_over_the_size_cap()
    {
        fs.AddFile("dev", "big.log", "TODO in a big file", size: 5 * 1024 * 1024);
        var run = await Run("TODO", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { MaxFileBytes = 1024 * 1024 });
        Assert.DoesNotContain(run.Results, e => e.Name == "big.log");
        Assert.Equal(SearchStatus.Partial, run.Status);
        Assert.Contains("skipped", run.Coverage[0].Note);
    }

    [Fact]
    public async Task Content_search_caps_files_read()
    {
        var run = await Run("e", content: true, roots: [Root("dev")], contentOptions: new ContentOptions { MaxFiles = 2 });
        Assert.Equal(2, run.FilesRead);
        Assert.Equal(SearchStatus.Partial, run.Status);
        Assert.Contains("stopped after reading", run.Coverage[0].Note);
    }

    [Theory]
    [InlineData("ext:cs TODO tidy", "ext:cs", "TODO tidy")]
    [InlineData("\"exact phrase\" path:src", "path:src", "exact phrase")]
    [InlineData("-ext:log error", "-ext:log", "error")]
    [InlineData("foo:bar", "", "foo:bar")]
    public void Splits_operators_from_pattern(string query, string ops, string text)
    {
        Assert.Equal((ops, text), FileSearchService.SplitOperators(query));
    }
}
