using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

/// <summary>A clock the test controls. Defaults to 2026-03-10 09:00 at UTC+0.</summary>
public sealed class FakeClock : IClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => Now = Now.Add(by);
}

/// <summary>A store wired like the app (automation on) with services and one empty workspace and board.</summary>
public sealed class TestApp
{
    public TestApp(bool withBoard = true)
    {
        Clock = new FakeClock();
        Store = new ProjectStore(Clock) { Automation = new AutomationEngine() };
        Workspaces = new WorkspaceService(Store);
        Boards = new BoardService(Store);
        Lists = new ListService(Store);
        Cards = new CardService(Store);
        Templates = new TemplateService(Store);
        if (withBoard)
        {
            Workspace = Workspaces.Create("Test workspace");
            Board = Boards.Create(Workspace.Id, "Test board");
        }
    }

    public FakeClock Clock { get; }
    public ProjectStore Store { get; }
    public WorkspaceService Workspaces { get; }
    public BoardService Boards { get; }
    public ListService Lists { get; }
    public CardService Cards { get; }
    public TemplateService Templates { get; }
    public Workspace Workspace { get; } = null!;
    public Board Board { get; } = null!;

    /// <summary>Active lists of the test board: Backlog, To Do, In Progress, Review, Done.</summary>
    public IReadOnlyList<BoardList> BoardLists => Store.ActiveListsOf(Board.Id);

    public BoardList List(string name) => BoardLists.First(l => l.Name == name);

    public IReadOnlyList<string> Titles(BoardList list) => Store.ActiveCardsIn(list.Id).Select(c => c.Title).ToList();
}
