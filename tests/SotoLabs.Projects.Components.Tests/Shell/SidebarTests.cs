using AngleSharp.Dom;
using SotoLabs.Projects.Components.Shell;

namespace SotoLabs.Projects.ComponentTests;

public sealed class SidebarTests : ProjectsTestContext
{
    private static List<string> NavTexts(IEnumerable<IElement> links) =>
        links.Select(l => l.QuerySelector(".pm-nav-text")!.TextContent).ToList();

    private static List<string> BoardsOf(IRenderedComponent<Sidebar> cut, string workspace) =>
        NavTexts(cut.FindAll(".pm-ws-group")
            .Single(g => g.QuerySelector(":scope > a .pm-nav-text")!.TextContent == workspace)
            .QuerySelectorAll(".pm-nav-boards a"));

    private static List<string> Starred(IRenderedComponent<Sidebar> cut)
    {
        // Starred boards are the links between the "Starred" heading and the "Workspaces" heading.
        var result = new List<string>();
        var heading = cut.FindAll(".pm-nav-section").FirstOrDefault(s => s.TextContent.Trim() == "Starred");
        for (var e = heading?.NextElementSibling; e is not null && !e.ClassList.Contains("pm-nav-section"); e = e.NextElementSibling)
            result.Add(e.QuerySelector(".pm-nav-text")!.TextContent);
        return result;
    }

    [Fact]
    public void Lists_workspaces_with_their_boards()
    {
        Workspaces.EnsureDefaultWorkspace();
        var (team, _) = CreateBoard("Team", "Roadmap");
        Boards.Create(team.Id, "Hiring");

        var cut = Render<Sidebar>();

        Assert.Equal(["Personal", "Team"], NavTexts(cut.FindAll(".pm-ws-group > a")));
        Assert.Equal(["Getting Started"], BoardsOf(cut, "Personal"));
        Assert.Equal(["Roadmap", "Hiring"], BoardsOf(cut, "Team"));
        var roadmap = Store.Boards.Values.Single(b => b.Name == "Roadmap");
        Assert.Contains(cut.FindAll(".pm-nav-boards a"), a => a.GetAttribute("href") == $"projects/b/{roadmap.Id}");
    }

    [Fact]
    public void Board_created_after_render_appears_in_the_sidebar()
    {
        // Regression: the sidebar's OnInitialized override once skipped base.OnInitialized(), so it never
        // subscribed to Store.Changed and new boards only appeared after a reload.
        var (team, _) = CreateBoard("Team", "Roadmap");
        var cut = Render<Sidebar>();
        Assert.Equal(["Roadmap"], BoardsOf(cut, "Team"));

        Boards.Create(team.Id, "Launch plan");

        cut.WaitForAssertion(() => Assert.Equal(["Roadmap", "Launch plan"], BoardsOf(cut, "Team")));
    }

    [Fact]
    public void Workspace_created_after_render_appears_in_the_sidebar()
    {
        CreateBoard("Team", "Roadmap");
        var cut = Render<Sidebar>();

        Workspaces.Create("Side projects");

        cut.WaitForAssertion(() => Assert.Equal(["Team", "Side projects"], NavTexts(cut.FindAll(".pm-ws-group > a"))));
    }

    [Fact]
    public void Starred_boards_are_listed_under_Starred_and_update_when_starred()
    {
        Workspaces.EnsureDefaultWorkspace(); // "Getting Started" is starred on first run
        var (_, roadmap) = CreateBoard("Team", "Roadmap");
        var cut = Render<Sidebar>();
        Assert.Equal(["Getting Started"], Starred(cut));

        Boards.ToggleFavorite(roadmap);

        cut.WaitForAssertion(() => Assert.Equal(["Getting Started", "Roadmap"], Starred(cut)));
    }

    [Fact]
    public void No_Starred_section_without_starred_boards()
    {
        CreateBoard("Team", "Roadmap");

        var cut = Render<Sidebar>();

        Assert.Empty(Starred(cut));
        Assert.DoesNotContain(cut.FindAll(".pm-nav-section"), s => s.TextContent.Trim() == "Starred");
    }

    [Fact]
    public void Archived_boards_and_workspaces_are_hidden()
    {
        var (team, roadmap) = CreateBoard("Team", "Roadmap");
        var hiring = Boards.Create(team.Id, "Hiring");
        Boards.ToggleFavorite(hiring);
        var (old, _) = CreateBoard("Old stuff", "Legacy");
        var cut = Render<Sidebar>();
        Assert.Equal(["Hiring"], Starred(cut));

        Boards.Archive(hiring);
        Workspaces.Archive(old);

        cut.WaitForAssertion(() =>
        {
            Assert.Equal(["Roadmap"], BoardsOf(cut, "Team"));
            Assert.Equal(["Team"], NavTexts(cut.FindAll(".pm-ws-group > a")));
            Assert.Empty(Starred(cut));
        });
        _ = roadmap;
    }
}
