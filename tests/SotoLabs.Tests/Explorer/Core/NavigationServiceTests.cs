using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using SotoLabs.Tests.Explorer.Search;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class NavigationServiceTests
{
    private readonly InMemoryFileSystem fs = Workspace();
    private readonly NavigationService nav;
    private readonly PaneState pane = new();

    public NavigationServiceTests()
    {
        // The in-memory file system does not stamp ReadAt, so a listing's age is "very old":
        // an infinite freshness window means "always fresh", TimeSpan.Zero means "always stale".
        nav = new NavigationService(fs)
        {
            FreshFor = TimeSpan.MaxValue,
            LocationEntries = () =>
            [
                new FileEntry("dev", NavigationService.LocationsParent, "dev", true),
                new FileEntry("docs", NavigationService.LocationsParent, "docs", true),
            ],
        };
    }

    private static string[] Names(PaneState p) => p.View.Select(e => e.Name).ToArray();

    private Task<bool> Go(string root, string path, PaneState? p = null) => nav.NavigateAsync(p ?? pane, PaneLocation.Folder(root, path));

    [Fact]
    public async Task Navigate_lists_folders_first_and_loads_metadata()
    {
        var changes = 0;
        nav.PaneChanged += p => changes++;
        Assert.True(await Go("dev", "Projects/SotoLabs"));
        Assert.Equal(PaneLocation.Folder("dev", "Projects/SotoLabs"), pane.Location);
        Assert.False(pane.Loading);
        Assert.Null(pane.Error);
        Assert.NotNull(pane.Listing);
        Assert.Equal(["docs", "src", ".gitignore", "README.md"], Names(pane));
        Assert.Equal(300, pane.View.Single(e => e.Name == "README.md").Size);
        Assert.Equal(BaseTime + 2, pane.View.Single(e => e.Name == "README.md").ModifiedMs);
        Assert.Null(pane.View.Single(e => e.Name == "src").Size);
        Assert.True(pane.Listing!.MetadataComplete);
        Assert.True(changes > 0);
        Assert.Equal("docs", pane.Current!.Name);
    }

    [Fact]
    public async Task Hidden_entries_follow_ShowHidden()
    {
        nav.ShowHidden = false;
        await Go("dev", "Projects/SotoLabs");
        Assert.DoesNotContain(".gitignore", Names(pane));
    }

    [Fact]
    public async Task Fresh_cached_listings_are_reused_without_reading_again()
    {
        await Go("dev", "Projects");
        await Go("dev", "Projects/SotoLabs");
        Assert.Equal(2, fs.ListCalls);
        Assert.True(await nav.BackAsync(pane));
        Assert.Equal("Projects", pane.Location.Path);
        Assert.True(await nav.ForwardAsync(pane));
        Assert.Equal(2, fs.ListCalls);
        Assert.Equal(2, nav.CachedListings);
        Assert.NotNull(nav.Peek("dev", "Projects"));
    }

    [Fact]
    public async Task Stale_cached_listings_are_shown_then_revalidated()
    {
        nav.FreshFor = TimeSpan.Zero;
        await Go("dev", "Projects/Other");
        await Go("dev", "Projects");
        fs.AddFile("dev", "Projects/Other/added.txt", "new", BaseTime, size: 9);
        await nav.BackAsync(pane);
        Assert.Equal(3, fs.ListCalls);
        Assert.Equal(["added.txt", "notes.txt"], Names(pane));
        Assert.Equal(9, pane.View[0].Size);
        // The fresh listing replaced the cached one.
        Assert.Contains(nav.Peek("dev", "Projects/Other")!.Entries, e => e.Name == "added.txt");
    }

    [Fact]
    public async Task Revalidation_reports_a_folder_that_vanished_and_drops_it_from_the_cache()
    {
        nav.FreshFor = TimeSpan.Zero;
        await Go("dev", "Projects/Other");
        await Go("dev", "Projects");
        fs.Remove("dev", "Projects/Other");
        await nav.BackAsync(pane);
        Assert.Equal(FsErrorKind.NotFound, pane.ErrorKind);
        Assert.NotNull(pane.Error);
        Assert.Empty(pane.View);
        Assert.Null(pane.Listing);
        Assert.Null(nav.Peek("dev", "Projects/Other"));
    }

    [Fact]
    public async Task Up_goes_to_the_parent_and_focuses_the_folder_we_came_from()
    {
        await Go("dev", "Projects/SotoLabs/src");
        Assert.True(await nav.UpAsync(pane));
        Assert.Equal(PaneLocation.Folder("dev", "Projects/SotoLabs"), pane.Location);
        Assert.Equal("src", pane.Current!.Name);
        Assert.True(pane.History.CanGoBack);
        Assert.Equal("Projects/SotoLabs/src", pane.History.BackEntries[^1].Location.Path);
    }

    [Fact]
    public async Task Up_from_a_location_root_shows_the_locations_and_focuses_that_location()
    {
        await Go("docs", "");
        Assert.True(await nav.UpAsync(pane));
        Assert.True(pane.Location.IsEmpty);
        Assert.Null(pane.Listing);
        Assert.Equal(["dev", "docs"], Names(pane));
        Assert.Equal("docs", pane.Current!.RootId);
        Assert.False(await nav.UpAsync(pane));
        Assert.True(pane.Location.IsEmpty);
    }

    [Fact]
    public async Task Repeated_Up_never_climbs_above_the_mounted_root()
    {
        await Go("dev", "Projects/SotoLabs/src");
        var visited = new List<PaneLocation>();
        for (var i = 0; i < 10 && await nav.UpAsync(pane); i++) visited.Add(pane.Location);
        Assert.Equal(
        [
            PaneLocation.Folder("dev", "Projects/SotoLabs"),
            PaneLocation.Folder("dev", "Projects"),
            PaneLocation.Folder("dev", ""),
            PaneLocation.None,
        ], visited);
        Assert.All(visited, l => Assert.Equal(l.Path, EntryPath.Normalize(l.Path)));
    }

    [Fact]
    public async Task Up_from_a_search_returns_to_its_base_folder_or_the_start_view()
    {
        await nav.NavigateAsync(pane, PaneLocation.Search("x", SearchScope.Subtree, "dev", "Projects"));
        Assert.True(await nav.UpAsync(pane));
        Assert.Equal(PaneLocation.Folder("dev", "Projects"), pane.Location);

        await nav.NavigateAsync(pane, PaneLocation.Search("x", SearchScope.AllLocations));
        Assert.True(await nav.UpAsync(pane));
        Assert.True(pane.Location.IsEmpty);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../docs")]
    [InlineData("Projects/../..")]
    [InlineData("Projects/../../docs")]
    [InlineData("/Projects")]
    [InlineData("Projects\\SotoLabs")]
    [InlineData("Projects//SotoLabs")]
    [InlineData("./Projects")]
    [InlineData("Projects\0")]
    public async Task Paths_that_are_not_canonical_or_escape_the_root_are_never_listed(string path)
    {
        Assert.False(await Go("dev", path));
        Assert.Equal(FsErrorKind.NotFound, pane.ErrorKind);
        Assert.Empty(pane.View);
        Assert.Equal(0, nav.CachedListings);
    }

    [Fact]
    public async Task Errors_are_reported_per_kind()
    {
        Assert.False(await Go("dev", "Denied"));
        Assert.Equal(FsErrorKind.PermissionDenied, pane.ErrorKind);
        Assert.False(await Go("dev", "top.txt"));
        Assert.Equal(FsErrorKind.NotADirectory, pane.ErrorKind);
        Assert.False(await Go("unmounted", ""));
        Assert.Equal(FsErrorKind.Unavailable, pane.ErrorKind);
        // A successful navigation clears the error.
        Assert.True(await Go("dev", ""));
        Assert.Null(pane.Error);
        Assert.Equal(FsErrorKind.None, pane.ErrorKind);
    }

    [Fact]
    public async Task Navigating_to_the_current_location_does_not_add_history()
    {
        await Go("dev", "Projects");
        await Go("dev", "Projects");
        Assert.False(pane.History.CanGoBack);
        await nav.NavigateAsync(pane, PaneLocation.Folder("dev", ""), NavigationKind.Replace);
        Assert.False(pane.History.CanGoBack);
    }

    [Fact]
    public async Task Back_restores_the_focused_item_and_forward_is_truncated_by_new_navigation()
    {
        await Go("dev", "Projects/SotoLabs");
        pane.FocusName("README.md");
        await Go("dev", "Projects/SotoLabs/src");
        await nav.BackAsync(pane);
        Assert.Equal("README.md", pane.Current!.Name);
        Assert.True(pane.History.CanGoForward);
        await Go("dev", "Projects/Other");
        Assert.False(pane.History.CanGoForward);
        Assert.False(await nav.ForwardAsync(pane));
    }

    [Fact]
    public async Task Panes_keep_separate_histories()
    {
        var other = new PaneState();
        await Go("dev", "Projects");
        await Go("dev", "Projects/Other");
        await Go("docs", "", other);
        Assert.True(pane.History.CanGoBack);
        Assert.False(other.History.CanGoBack);
        Assert.False(await nav.BackAsync(other));
        Assert.True(await nav.BackAsync(pane));
        Assert.Equal(PaneLocation.Folder("docs", ""), other.Location);
    }

    [Fact]
    public async Task Refresh_rereads_the_folder_and_keeps_the_cursor()
    {
        await Go("dev", "Projects/SotoLabs");
        pane.FocusName("README.md");
        fs.AddFile("dev", "Projects/SotoLabs/zz.txt", "z");
        var calls = fs.ListCalls;
        await nav.RefreshAsync(pane);
        Assert.Equal(calls + 1, fs.ListCalls);
        Assert.Contains("zz.txt", Names(pane));
        Assert.Equal("README.md", pane.Current!.Name);
    }

    [Fact]
    public async Task Search_locations_change_the_pane_without_listing()
    {
        await Go("dev", "Projects");
        var calls = fs.ListCalls;
        await nav.NavigateAsync(pane, PaneLocation.Search("readme", SearchScope.Subtree, "dev", "Projects"));
        Assert.True(pane.Location.IsSearch);
        Assert.Null(pane.Listing);
        Assert.Empty(pane.View);
        Assert.Equal(calls, fs.ListCalls);
        Assert.Equal(PaneLocation.Folder("dev", "Projects"), pane.History.BackEntries[^1].Location);
    }

    [Fact]
    public async Task Relevance_sort_is_reset_when_leaving_search_results()
    {
        pane.Sort = new SortSpec(SortColumn.Relevance, false);
        await Go("dev", "Projects");
        Assert.Equal(SortColumn.Name, pane.Sort.Column);
    }

    [Fact]
    public async Task A_superseded_navigation_never_overwrites_the_newer_one()
    {
        var gated = new GatedFileSystem(fs);
        var slow = new NavigationService(gated);
        var first = slow.NavigateAsync(pane, PaneLocation.Folder("dev", "Projects"));
        var second = slow.NavigateAsync(pane, PaneLocation.Folder("docs", ""));
        gated.Release();
        Assert.False(await first);
        Assert.True(await second);
        Assert.Equal(PaneLocation.Folder("docs", ""), pane.Location);
        Assert.Equal(["letter.txt"], Names(pane));
    }

    [Fact]
    public async Task GetListingAsync_caches_successes_only()
    {
        var a = await nav.GetListingAsync("dev", "Projects");
        var b = await nav.GetListingAsync("dev", "Projects");
        Assert.Same(a, b);
        Assert.Equal(1, fs.ListCalls);

        var missing = await nav.GetListingAsync("dev", "nope");
        Assert.False(missing.Ok);
        Assert.Null(nav.Peek("dev", "nope"));

        nav.FreshFor = TimeSpan.Zero;
        Assert.Same(a, await nav.GetListingAsync("dev", "Projects", allowStale: true));
        var fresh = await nav.GetListingAsync("dev", "Projects", allowStale: false);
        Assert.NotSame(a, fresh);
        Assert.Same(fresh, nav.Peek("dev", "Projects"));
    }

    [Fact]
    public async Task EnsureMetadataAsync_fills_sizes_of_a_cached_listing()
    {
        var listing = await nav.GetListingAsync("dev", "Projects/SotoLabs/src");
        Assert.All(listing.Entries, e => Assert.Null(e.Size));
        await nav.EnsureMetadataAsync(listing);
        Assert.True(listing.MetadataComplete);
        Assert.Equal(100, listing.Entries.Single(e => e.Name == "Program.cs").Size);
    }

    [Fact]
    public async Task Cache_is_a_bounded_LRU()
    {
        var many = new InMemoryFileSystem();
        for (var i = 0; i < NavigationService.MaxCachedListings + 6; i++) many.AddDirectory("m", $"d{i:00}");
        var service = new NavigationService(many);
        for (var i = 0; i < NavigationService.MaxCachedListings; i++) await service.GetListingAsync("m", $"d{i:00}");
        Assert.Equal(NavigationService.MaxCachedListings, service.CachedListings);

        // Touch d00 so d01 becomes the least recently used.
        await service.GetListingAsync("m", "d00");
        await service.GetListingAsync("m", $"d{NavigationService.MaxCachedListings:00}");
        Assert.Equal(NavigationService.MaxCachedListings, service.CachedListings);
        Assert.NotNull(service.Peek("m", "d00"));
        Assert.Null(service.Peek("m", "d01"));
        Assert.NotNull(service.Peek("m", "d02"));

        for (var i = 0; i < 5; i++) await service.GetListingAsync("m", $"x{i}"); // failures are not cached
        Assert.Equal(NavigationService.MaxCachedListings, service.CachedListings);
        Assert.Equal(NavigationService.MaxCachedListings, service.Listings.Count());
    }

    [Fact]
    public async Task Invalidate_by_root_path_and_recursion()
    {
        await nav.GetListingAsync("dev", "");
        await nav.GetListingAsync("dev", "Projects");
        await nav.GetListingAsync("dev", "Projects/SotoLabs");
        await nav.GetListingAsync("dev", "Projects/SotoLabs/src");
        await nav.GetListingAsync("docs", "");

        nav.Invalidate("dev", "Projects/SotoLabs", recursive: false);
        Assert.Null(nav.Peek("dev", "Projects/SotoLabs"));
        Assert.NotNull(nav.Peek("dev", "Projects/SotoLabs/src"));

        nav.Invalidate("dev", "Projects", recursive: true);
        Assert.Null(nav.Peek("dev", "Projects/SotoLabs/src"));
        Assert.NotNull(nav.Peek("dev", ""));

        nav.Invalidate("dev");
        Assert.Null(nav.Peek("dev", ""));
        Assert.NotNull(nav.Peek("docs", ""));

        nav.InvalidateAll();
        Assert.Equal(0, nav.CachedListings);
    }

    [Fact]
    public async Task Start_view_lists_the_location_entries()
    {
        Assert.True(await nav.NavigateAsync(pane, PaneLocation.None));
        Assert.Equal(["dev", "docs"], Names(pane));
        Assert.All(pane.View, e => Assert.Equal(NavigationService.LocationsParent, e.ParentPath));
        Assert.Equal(0, fs.ListCalls);
    }
}
