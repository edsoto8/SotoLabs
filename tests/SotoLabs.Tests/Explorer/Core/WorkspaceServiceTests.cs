using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using static SotoLabs.Tests.Explorer.Core.CoreFixtures;

namespace SotoLabs.Tests.Explorer.Core;

public class WorkspaceServiceTests
{
    private readonly InMemoryKeyValueStore store = new();

    private static ExplorerTab FolderTab()
    {
        var tab = new ExplorerTab();
        var pane = tab.ActivePane;
        pane.Location = PaneLocation.Folder("dev", "Projects/SotoLabs");
        pane.SetItems([File("a.md"), File("b.md"), File("c.txt")], showHidden: true);
        pane.SetSort(new SortSpec(SortColumn.Size, true), showHidden: true);
        pane.SetFilter("ext:md", showHidden: true);
        pane.FocusName("b.md");
        pane.ViewMode = ViewMode.Grid;
        pane.ScrollTop = 42.5;
        for (var i = 0; i < 25; i++) pane.History.Push(new HistoryEntry(PaneLocation.Folder("dev", "p" + i), "sel" + i, i));
        return tab;
    }

    private static ExplorerTab DualSearchTab()
    {
        var tab = new ExplorerTab();
        tab.ActivePane.Location = PaneLocation.Search("invoice", SearchScope.AllLocations, title: "Invoices") with { Content = true };
        tab.Panes.Add(new PaneState { Location = PaneLocation.Folder("docs", "") });
        tab.ActivePaneIndex = 1;
        tab.Panes[1].History.Load([], [new HistoryEntry(PaneLocation.Search("x", SearchScope.Subtree, "docs", "a"), null, 0)]);
        return tab;
    }

    [Fact]
    public void Capture_records_every_pane_setting()
    {
        var snapshot = WorkspaceService.Capture([FolderTab(), DualSearchTab()], 1, []);
        Assert.Equal(1, snapshot.ActiveTab);
        var pane = snapshot.Tabs[0].Panes.Single();
        Assert.Equal(PaneLocation.Folder("dev", "Projects/SotoLabs"), pane.Location);
        Assert.Equal("b.md", pane.Selected);
        Assert.Equal(42.5, pane.ScrollTop);
        Assert.Equal(SortColumn.Size, pane.SortBy);
        Assert.True(pane.SortDescending);
        Assert.Equal(ViewMode.Grid, pane.ViewMode);
        Assert.Equal("ext:md", pane.Filter);
        Assert.Equal(20, pane.Back.Count);
        Assert.Equal("p24", pane.Back[^1].Location.Path);
        Assert.Equal(2, snapshot.Tabs[1].Panes.Count);
        Assert.Equal(1, snapshot.Tabs[1].ActivePane);
        Assert.Null(snapshot.Tabs[1].Panes[1].Filter);
    }

    [Fact]
    public async Task Snapshot_round_trips_through_storage()
    {
        var closed = Enumerable.Range(0, 12).Select(i => new TabSnapshot { Panes = [new PaneSnapshot { Location = PaneLocation.Folder("dev", "closed" + i) }] });
        var snapshot = WorkspaceService.Capture([FolderTab(), DualSearchTab()], 1, closed);
        Assert.Equal(10, snapshot.ClosedTabs.Count);
        Assert.Equal("closed2", snapshot.ClosedTabs[0].Panes[0].Location.Path);

        var service = new WorkspaceService(store);
        Assert.True(await service.SaveAsync(snapshot));
        var loaded = await new WorkspaceService(store).LoadAsync();
        Assert.NotNull(loaded);
        Assert.Equal(ExplorerJson.Serialize(snapshot), ExplorerJson.Serialize(loaded));

        var search = loaded!.Tabs[1].Panes[0].Location;
        Assert.Equal(PaneLocation.Search("invoice", SearchScope.AllLocations, title: "Invoices") with { Content = true }, search);
        Assert.True(search.IsSearch);
        Assert.Equal(snapshot.Tabs[0].Panes[0].Back, loaded.Tabs[0].Panes[0].Back);
        Assert.Equal(snapshot.Tabs[1].Panes[1].Forward, loaded.Tabs[1].Panes[1].Forward);
        Assert.Equal(ViewMode.Grid, loaded.Tabs[0].Panes[0].ViewMode);
    }

    [Fact]
    public async Task Enums_are_stored_by_name()
    {
        await new WorkspaceService(store).SaveAsync(WorkspaceService.Capture([FolderTab()], 0, []));
        var json = store.Documents[WorkspaceService.Key];
        Assert.Contains("\"Grid\"", json);
        Assert.Contains("\"Size\"", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{bad json")]
    [InlineData("[]")]
    public async Task Missing_or_corrupt_workspace_loads_as_null(string? json)
    {
        if (json is not null) store.Documents[WorkspaceService.Key] = json;
        Assert.Null(await new WorkspaceService(store).LoadAsync());
    }

    [Fact]
    public async Task Clear_removes_the_stored_workspace()
    {
        var service = new WorkspaceService(store);
        await service.SaveAsync(new WorkspaceSnapshot());
        Assert.True(await service.ClearAsync());
        Assert.Null(await service.LoadAsync());
    }

    [Fact]
    public async Task Malicious_names_in_a_workspace_round_trip_verbatim()
    {
        var tab = new ExplorerTab();
        tab.ActivePane.Location = PaneLocation.Folder("dev", string.Join('/', MaliciousNames));
        tab.ActivePane.SetItems(MaliciousNames.Select(n => File(n)), showHidden: true);
        tab.ActivePane.FocusName("<script>alert(1)<\u2215script>.txt");
        var service = new WorkspaceService(store);
        await service.SaveAsync(WorkspaceService.Capture([tab], 0, []));
        var pane = (await service.LoadAsync())!.Tabs[0].Panes[0];
        Assert.Equal(string.Join('/', MaliciousNames), pane.Location.Path);
        Assert.Equal("<script>alert(1)<\u2215script>.txt", pane.Selected);
    }
}
