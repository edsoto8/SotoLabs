using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Search.SearchFixtures;

namespace SotoLabs.Tests.Explorer.Search;

public class QuickOpenServiceTests
{
    private readonly FileIndexService index;
    private readonly QuickOpenService quickOpen;

    public QuickOpenServiceTests()
    {
        var fs = Workspace();
        index = new FileIndexService(fs, new InMemoryIndexStore());
        index.StartBuild("dev", new IndexBuildOptions { Exclusions = [] }).Completion.GetAwaiter().GetResult();
        index.StartBuild("docs", new IndexBuildOptions { Exclusions = [] }).Completion.GetAwaiter().GetResult();
        quickOpen = new QuickOpenService(index);
    }

    private IReadOnlyList<QuickOpenResult> Q(string text, params QuickOpenCandidate[] extra) => quickOpen.Query(text, extra);

    [Theory]
    [InlineData("program cs", "Projects/SotoLabs/src/Program.cs")]
    [InlineData("readme", "Projects/SotoLabs/README.md")]
    [InlineData("sql settlement", "Scripts/settlement_report.sql")]
    [InlineData("proj sotolab", "Projects/SotoLabs")]
    [InlineData("invoice pdf", "Invoices/invoice-2023.pdf")]
    [InlineData("SettlementService", "Projects/SotoLabs/src/Services/SettlementService.cs")]
    public void Example_queries_rank_the_expected_item_first(string text, string expected)
    {
        var results = Q(text);
        Assert.NotEmpty(results);
        Assert.Equal(expected, results[0].Path);
    }

    [Fact]
    public void Invoice_pdf_finds_both_invoices_and_nothing_else()
    {
        var results = Q("invoice pdf");
        Assert.Equal(["invoice-2023.pdf", "invoice-2024.pdf"], results.Select(r => r.Name).Order());
        Assert.All(results, r => Assert.Equal("docs", r.RootId));
    }

    [Fact]
    public void Results_carry_ranges_kind_and_directory()
    {
        var r = Q("program cs")[0];
        Assert.Equal("Program.cs", r.Name);
        Assert.Equal("Projects/SotoLabs/src", r.DirectoryPath);
        Assert.Equal(FileKind.Code, r.Kind);
        Assert.Equal(QuickOpenSource.Index, r.Source);
        Assert.Equal([new MatchRange(0, 7), new MatchRange(8, 2)], r.NameRanges);
        Assert.Equal(BaseTime, r.ModifiedMs);
        Assert.Equal(new EntryRef("dev", "Projects/SotoLabs/src/Program.cs", false), r.Ref);
    }

    [Fact]
    public void Exact_beats_prefix_beats_fuzzy()
    {
        var names = Q("payments").Select(r => r.Name).ToList();
        Assert.Equal("Payments.cs", names[0]);
    }

    [Fact]
    public void Empty_query_lists_recent_bookmarks_and_frequent_by_boost()
    {
        var results = Q("",
            new QuickOpenCandidate("dev", "Scripts", true, QuickOpenSource.Frequent, Boost: 10),
            new QuickOpenCandidate("docs", "", true, QuickOpenSource.Bookmark, DisplayName: "Documents"),
            new QuickOpenCandidate("dev", "Scripts/cleanup.sql", false, QuickOpenSource.Recent, Boost: 50),
            new QuickOpenCandidate("dev", "web/app.js", false, QuickOpenSource.Listing));
        Assert.Equal(["Documents", "cleanup.sql", "Scripts"], results.Select(r => r.Name));
    }

    [Fact]
    public void Boosted_candidates_outrank_equal_index_matches_and_are_deduplicated()
    {
        var plain = Q("cleanup");
        Assert.Equal(QuickOpenSource.Index, plain[0].Source);
        var boosted = Q("cleanup", new QuickOpenCandidate("dev", "Scripts/cleanup.sql", false, QuickOpenSource.Recent, Boost: 200));
        Assert.Single(boosted, r => r.Path == "Scripts/cleanup.sql");
        Assert.Equal(QuickOpenSource.Recent, boosted[0].Source);
        Assert.True(boosted[0].Score > plain[0].Score);
    }

    [Fact]
    public void Candidates_match_by_display_name()
    {
        var results = Q("documents", new QuickOpenCandidate("docs", "", true, QuickOpenSource.Bookmark, DisplayName: "Documents"));
        Assert.Equal("Documents", results[0].Name);
    }

    [Fact]
    public void Incremental_narrowing_gives_the_same_results_as_a_fresh_query()
    {
        quickOpen.Query("sett", []);
        var narrowed = quickOpen.Query("settl", []);
        Assert.True(quickOpen.LastWasIncremental);
        var fresh = new QuickOpenService(index).Query("settl", []);
        Assert.Equal(fresh.Select(r => (r.Path, r.Score)), narrowed.Select(r => (r.Path, r.Score)));
    }

    [Fact]
    public void Short_tokens_negations_and_index_changes_disable_narrowing()
    {
        quickOpen.Query("pr", []);
        quickOpen.Query("pro", []);
        Assert.False(quickOpen.LastWasIncremental);

        quickOpen.Query("-pro", []);
        quickOpen.Query("-prog", []);
        Assert.False(quickOpen.LastWasIncremental);

        quickOpen.Query("prog", []);
        index.Import(new IndexedLocation("extra", [new FileEntry("extra", "", "programme.txt", false)], 1, true, 0, 0, []));
        var results = quickOpen.Query("progr", []);
        Assert.False(quickOpen.LastWasIncremental);
        Assert.Contains(results, r => r.Name == "programme.txt");
    }

    [Fact]
    public void Root_filter_limits_indexes()
    {
        Assert.Empty(quickOpen.Query("invoice", [], rootIds: ["dev"]));
        Assert.NotEmpty(quickOpen.Query("invoice", [], rootIds: ["docs"]));
    }

    [Fact]
    public void Limit_is_respected()
    {
        Assert.Equal(3, quickOpen.Query("e", [], limit: 3).Count);
    }

    [Fact]
    public void Operators_work_in_quick_open()
    {
        var results = quickOpen.Query("ext:sql", []);
        Assert.Equal(["cleanup.sql", "settlement_report.sql"], results.Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Large_index_query_is_fast_enough()
    {
        var entries = new List<FileEntry>(100_000);
        for (var i = 0; i < 100_000; i++)
        {
            entries.Add(new FileEntry("big", $"src/module{i % 500}/sub{i % 37}", $"File{i}Handler.cs", false) { Size = i, ModifiedMs = i });
        }

        index.Import(new IndexedLocation("big", entries, 1, true, 0, 0, []));
        var service = new QuickOpenService(index);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var results = service.Query("file4242 handler", [], rootIds: ["big"]);
        sw.Stop();
        Assert.Equal("File4242Handler.cs", results[0].Name);
        Assert.Equal(100_000, service.LastScanned);
        // Generous bound for CI (JIT); browser (WASM) numbers are measured on /explorer/benchmark.
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds} ms");
    }
}
