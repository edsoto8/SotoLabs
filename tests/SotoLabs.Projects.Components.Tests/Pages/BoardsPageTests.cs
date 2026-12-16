using SotoLabs.Projects.Pages;

namespace SotoLabs.Projects.ComponentTests;

public sealed class BoardsPageTests : ProjectsTestContext
{
    private static List<string> TileNames(AngleSharp.Dom.IElement section) =>
        section.QuerySelectorAll(".pm-tile-name").Select(t => t.TextContent).ToList();

    private static AngleSharp.Dom.IElement Section(IRenderedComponent<BoardsPage> cut, string label) =>
        cut.FindAll("section.pm-section").Single(s => s.GetAttribute("aria-label") == label);

    [Fact]
    public void Shows_starred_boards_and_a_section_per_workspace()
    {
        Workspaces.EnsureDefaultWorkspace();
        var (team, roadmap) = CreateBoard("Team", "Roadmap");
        Boards.Create(team.Id, "Hiring");
        Cards.Create(List(roadmap, "To Do").Id, "Only card");

        var cut = Render<BoardsPage>();

        var starred = cut.Find("section[aria-labelledby=pm-starred]");
        Assert.Equal(["Getting Started"], TileNames(starred));
        Assert.Equal("Personal", starred.QuerySelector(".pm-tile-meta span")!.TextContent);

        var teamSection = Section(cut, "Team");
        Assert.Equal(["Roadmap", "Hiring"], TileNames(teamSection));
        Assert.Contains("2 boards", teamSection.QuerySelector(".pm-section-head")!.TextContent);
        Assert.Equal("1 card", teamSection.QuerySelector($"a[data-board-tile='{roadmap.Id}'] .pm-tile-meta span")!.TextContent);
        Assert.Equal(["Getting Started"], TileNames(Section(cut, "Personal")));
    }

    [Fact]
    public void Starring_a_board_tile_adds_it_to_the_starred_section()
    {
        var (_, roadmap) = CreateBoard("Team", "Roadmap");
        var cut = Render<BoardsPage>();
        Assert.Empty(cut.FindAll("section[aria-labelledby=pm-starred]"));

        cut.Find($"a[data-board-tile='{roadmap.Id}'] button.pm-tile-star").Click();

        Assert.True(Store.FindBoard(roadmap.Id)!.IsFavorite);
        cut.WaitForAssertion(() => Assert.Equal(["Roadmap"], TileNames(cut.Find("section[aria-labelledby=pm-starred]"))));
    }

    [Fact]
    public void Archived_boards_are_hidden_and_linked_to_the_archive()
    {
        var (team, roadmap) = CreateBoard("Team", "Roadmap");
        var old = Boards.Create(team.Id, "Old plan");
        Boards.ToggleFavorite(old);
        Boards.Archive(old);

        var cut = Render<BoardsPage>();

        Assert.Equal(["Roadmap"], TileNames(Section(cut, "Team")));
        Assert.Empty(cut.FindAll("section[aria-labelledby=pm-starred]"));
        Assert.Equal("View 1 archived board", cut.Find("a[href='projects/archive']").TextContent);
        _ = roadmap;
    }

    [Fact]
    public void Recently_viewed_boards_follow_the_preferences()
    {
        var (_, roadmap) = CreateBoard("Team", "Roadmap");
        var cut = Render<BoardsPage>();
        Assert.Empty(cut.FindAll("section[aria-labelledby=pm-recent]"));

        cut.InvokeAsync(() => Ui.NoteBoardOpenedAsync(roadmap.Id));

        cut.WaitForAssertion(() => Assert.Equal(["Roadmap"], TileNames(cut.Find("section[aria-labelledby=pm-recent]"))));
    }

    [Fact]
    public void Without_workspaces_offers_to_create_one()
    {
        var cut = Render<BoardsPage>();

        Assert.Contains("No workspaces yet", cut.Find(".pm-empty").TextContent);
    }
}
