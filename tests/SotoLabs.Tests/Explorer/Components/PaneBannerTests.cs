using Bunit;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

public class PaneBannerTests : ExplorerComponentTestContext
{
    private readonly List<string> events = [];

    private IRenderedComponent<PaneBanner> RenderBanner(PaneState pane, MountedLocation? mount, string? status = null, IndexStatus? index = null,
        IReadOnlyList<ContentMatch>? matches = null) =>
        Render<PaneBanner>(p => p
            .Add(x => x.Pane, pane)
            .Add(x => x.Mount, mount)
            .Add(x => x.StatusText, status)
            .Add(x => x.IndexStatus, index)
            .Add(x => x.CurrentMatches, matches)
            .Add(x => x.OnReconnect, () => events.Add("reconnect"))
            .Add(x => x.OnRelocate, () => events.Add("relocate"))
            .Add(x => x.OnCancelSearch, () => events.Add("cancel"))
            .Add(x => x.OnSaveSearch, () => events.Add("save"))
            .Add(x => x.OnClearFilter, () => events.Add("clear"))
            .Add(x => x.OnBuildIndex, () => events.Add("index")));

    private static PaneState FolderPane(string path = "src", string? error = null, FsErrorKind kind = FsErrorKind.None) =>
        new() { Location = PaneLocation.Folder(Root, path), Error = error, ErrorKind = kind };

    private static List<string> Buttons(IRenderedComponent<PaneBanner> cut) => cut.FindAll("button").Select(b => b.TextContent.Trim()).ToList();

    [Fact]
    public void Healthy_folder_shows_nothing()
    {
        var cut = RenderBanner(FolderPane(), Mount());
        Assert.Equal("", cut.Markup.Trim());
    }

    [Fact]
    public void Permission_needed_offers_reconnect()
    {
        var cut = RenderBanner(FolderPane(), Mount(status: MountStatus.NeedsPermission));
        var alert = cut.Find("[role=alert]");
        Assert.Contains("Projects needs read permission again", alert.TextContent);
        Assert.Contains("read-only", alert.TextContent);
        Assert.Equal(["Reconnect"], Buttons(cut));
        cut.Find("button").Click();
        Assert.Equal(["reconnect"], events);
    }

    [Fact]
    public void Permission_denied_error_offers_reconnect()
    {
        var cut = RenderBanner(FolderPane(error: "denied", kind: FsErrorKind.PermissionDenied), Mount());
        Assert.Contains("needs read permission again", cut.Find("[role=alert]").TextContent);
        Assert.Equal(["Reconnect"], Buttons(cut));
    }

    [Fact]
    public void Missing_location_root_offers_relocate()
    {
        var cut = RenderBanner(FolderPane("", "gone", FsErrorKind.NotFound), Mount());
        Assert.Contains("Projects can't be found", cut.Find("[role=alert]").TextContent);
        Assert.Equal(["Relocate…"], Buttons(cut));
        cut.Find("button").Click();
        Assert.Equal(["relocate"], events);
    }

    [Fact]
    public void Missing_subfolder_explains_without_relocate()
    {
        var cut = RenderBanner(FolderPane("src/old", "gone", FsErrorKind.NotFound), Mount());
        Assert.Contains("This folder no longer exists", cut.Find("[role=alert]").TextContent);
        Assert.Empty(Buttons(cut));
    }

    [Fact]
    public void Unavailable_location_offers_reconnect_and_relocate()
    {
        var cut = RenderBanner(FolderPane("", "drive disconnected", FsErrorKind.Unavailable), Mount());
        Assert.Contains("Projects is unavailable: drive disconnected", cut.Find("[role=alert]").TextContent);
        Assert.Equal(["Reconnect", "Relocate…"], Buttons(cut));
    }

    [Fact]
    public void Snapshots_cannot_be_reconnected_or_relocated()
    {
        var cut = RenderBanner(FolderPane("", "gone", FsErrorKind.NotFound), Mount(kind: MountKind.Snapshot));
        Assert.NotNull(cut.Find("[role=alert]"));
        Assert.Empty(Buttons(cut));
    }

    [Fact]
    public void Error_text_is_rendered_as_text()
    {
        var cut = RenderBanner(FolderPane(error: "<img src=x onerror=alert(1)>", kind: FsErrorKind.Other), Mount());
        Assert.Contains("The folder could not be read: <img src=x onerror=alert(1)>", cut.Find("[role=alert]").TextContent);
        Assert.Empty(cut.FindAll("img"));
    }

    [Fact]
    public void Filter_banner_counts_and_clears()
    {
        var pane = FolderPane();
        pane.SetItems([File("src/report.txt"), File("src/notes.md"), File("src/repo.cs")], showHidden: true);
        pane.SetFilter("report", showHidden: true);
        var cut = RenderBanner(pane, Mount());
        var status = cut.Find("[role=status]");
        Assert.Contains("Filter report — 1 of 3 items", status.TextContent);
        cut.FindAll("button").Single(b => b.TextContent.StartsWith("Clear")).Click();
        Assert.Equal(["clear"], events);
    }

    private static PaneState SearchPane(SearchRun run, SearchScope scope = SearchScope.AllLocations)
    {
        var pane = new PaneState { Location = PaneLocation.Search(run.Query, scope, scope == SearchScope.AllLocations ? "" : Root), Search = run };
        return pane;
    }

    [Fact]
    public void Complete_search_says_so_and_offers_to_save()
    {
        var run = new SearchRun { Query = "ext:pdf", Status = SearchStatus.Complete };
        run.Coverage.Add(new SearchCoverage { RootId = Root, RootName = "Projects", Method = "live", Complete = true, Scanned = 1200 });
        var cut = RenderBanner(SearchPane(run), null, run.StatusText);
        Assert.Equal("0 found — complete", cut.Find(".sx-search-status").TextContent);
        Assert.Contains("Save search", Buttons(cut));
        Assert.DoesNotContain("Cancel (Esc)", Buttons(cut));
        Assert.Contains("What was searched", Buttons(cut));
    }

    [Fact]
    public void Running_search_can_be_cancelled()
    {
        var run = new SearchRun { Query = "x" };
        var cut = RenderBanner(SearchPane(run), null, run.StatusText);
        Assert.Contains("sx-running", cut.Find(".sx-search-banner").ClassList);
        cut.FindAll("button").Single(b => b.TextContent == "Cancel (Esc)").Click();
        Assert.Equal(["cancel"], events);
        Assert.DoesNotContain("Save search", Buttons(cut));
    }

    [Fact]
    public void Partial_search_is_never_presented_as_complete()
    {
        var run = new SearchRun { Query = "report", Status = SearchStatus.Partial };
        run.Coverage.Add(new SearchCoverage { RootId = Root, RootName = "Projects", Method = "live", Complete = false, Scanned = 50, Errors = 2, Excluded = 1 });
        var cut = RenderBanner(SearchPane(run), null, run.StatusText);
        Assert.Contains("partial results", cut.Find(".sx-search-status").TextContent);
        var details = cut.FindAll("button").Single(b => b.TextContent.Contains("Incomplete"));
        Assert.Equal("false", details.GetAttribute("aria-expanded"));
        details.Click();
        var coverage = cut.Find(".sx-coverage").TextContent;
        Assert.Contains("read live, incomplete", coverage);
        Assert.Contains("2 unreadable", coverage);
        Assert.Contains("1 excluded folders skipped", coverage);
        Assert.Equal("Hide details", cut.FindAll("button").Single(b => b.GetAttribute("aria-expanded") == "true").TextContent.Trim());
    }

    [Fact]
    public void Unmounted_or_disconnected_locations_are_listed_as_not_searched()
    {
        var run = new SearchRun { Query = "report", Status = SearchStatus.Partial };
        run.Coverage.Add(new SearchCoverage { RootId = Root, RootName = "Projects", Method = "index", Complete = true, Scanned = 900,
            IndexBuiltAt = DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeMilliseconds() });
        run.Coverage.Add(new SearchCoverage { RootId = "r2", RootName = "Photos", Method = "skipped", Note = "needs permission — reconnect to search it" });
        var cut = RenderBanner(SearchPane(run), null, run.StatusText);
        var toggle = cut.FindAll("button").Single(b => b.TextContent.Contains("not searched"));
        Assert.Equal("1 location not searched — details", toggle.TextContent.Trim());
        toggle.Click();
        var items = cut.FindAll(".sx-coverage li").Select(li => li.TextContent).ToList();
        Assert.Contains("searched the index (built 3 days ago)", items[0]);
        Assert.Contains("900 entries", items[0]);
        Assert.StartsWith("Photos:", items[1].Trim());
        Assert.Contains("not searched", items[1]);
        Assert.Contains("needs permission", items[1]);
        Assert.DoesNotContain("searched the index", items[1]);
        Assert.DoesNotContain("read live", items[1]);
        Assert.DoesNotContain("entries", items[1]);
    }

    [Fact]
    public void Search_errors_are_shown()
    {
        var run = new SearchRun { Query = "x", Status = SearchStatus.Partial };
        run.Errors.AddRange(["a unreadable", "b unreadable", "c unreadable", "d unreadable"]);
        var cut = RenderBanner(SearchPane(run), null, run.StatusText);
        var alert = cut.Find("[role=alert]");
        Assert.Contains("a unreadable · b unreadable · c unreadable", alert.TextContent);
        Assert.DoesNotContain("d unreadable", alert.TextContent);
    }

    [Fact]
    public void Not_indexed_location_gets_a_hint_to_build_an_index()
    {
        var run = new SearchRun { Query = "x", Status = SearchStatus.Complete };
        var cut = RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(), run.StatusText, new IndexStatus(IndexState.NotIndexed, null, 0, false, 0));
        Assert.Contains("isn't indexed, so each search reads folders live", cut.Find(".sx-banner-hint").TextContent);
        cut.FindAll("button").Single(b => b.TextContent == "Build index").Click();
        Assert.Equal(["index"], events);
    }

    [Fact]
    public void No_index_hint_for_indexed_snapshot_content_or_folder_filter_searches()
    {
        var notIndexed = new IndexStatus(IndexState.NotIndexed, null, 0, false, 0);
        var run = new SearchRun { Query = "x", Status = SearchStatus.Complete };
        Assert.Empty(RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(), run.StatusText, new IndexStatus(IndexState.Ready, 1, 10, true, 0)).FindAll(".sx-banner-hint"));
        Assert.Empty(RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(kind: MountKind.Snapshot), run.StatusText, notIndexed).FindAll(".sx-banner-hint"));
        Assert.Empty(RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(status: MountStatus.NeedsPermission), run.StatusText, notIndexed).FindAll(".sx-banner-hint"));
        Assert.Empty(RenderBanner(SearchPane(run, SearchScope.CurrentFolder), Mount(), run.StatusText, notIndexed).FindAll(".sx-banner-hint"));
        var content = new SearchRun { Query = "TODO", Content = true, Status = SearchStatus.Complete };
        Assert.Empty(RenderBanner(SearchPane(content, SearchScope.Subtree), Mount(), content.StatusText, notIndexed).FindAll(".sx-banner-hint"));
    }

    [Fact]
    public void Content_matches_highlight_the_hit_as_text()
    {
        var run = new SearchRun { Query = "TODO", Content = true, Status = SearchStatus.Complete };
        var matches = Enumerable.Range(1, 8).Select(i => new ContentMatch(i, "<b>x</b> TODO: fix", 9, 4)).ToList();
        var cut = RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(), run.StatusText, matches: matches);
        var lines = cut.FindAll(".sx-matches li");
        Assert.Equal(7, lines.Count);
        Assert.Equal("TODO", lines[0].QuerySelector("mark")!.TextContent);
        Assert.Equal("<b>x</b> TODO: fix", lines[0].QuerySelector(".sx-match-text")!.TextContent);
        Assert.Empty(cut.FindAll(".sx-matches b"));
        Assert.Contains("2 more in this file", lines[^1].TextContent);
    }

    [Fact]
    public void Out_of_range_match_offsets_do_not_throw()
    {
        var run = new SearchRun { Query = "TODO", Content = true, Status = SearchStatus.Complete };
        var cut = RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(), run.StatusText, matches: [new ContentMatch(1, "short", 3, 99), new ContentMatch(2, "short", 99, 2)]);
        Assert.Equal(["rt", ""], cut.FindAll(".sx-matches mark").Select(m => m.TextContent));
    }

    [Fact]
    public void Offers_no_file_changing_actions()
    {
        var run = new SearchRun { Query = "x", Status = SearchStatus.Complete };
        run.Coverage.Add(new SearchCoverage { RootId = Root, RootName = "Projects", Method = "live", Complete = true });
        AssertNoFileWriteActions(RenderBanner(SearchPane(run, SearchScope.Subtree), Mount(), run.StatusText, new IndexStatus(IndexState.NotIndexed, null, 0, false, 0)));
        AssertNoFileWriteActions(RenderBanner(FolderPane("", "gone", FsErrorKind.Unavailable), Mount()));
    }
}
