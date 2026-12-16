using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class WorkspaceTests
{
    [Fact]
    public void Create_TrimsAndAppendsAfterExisting()
    {
        var app = new TestApp();
        var second = app.Workspaces.Create("  Second  ", " desc ", " 🚀 ", "red");
        Assert.Equal("Second", second.Name);
        Assert.Equal("desc", second.Description);
        Assert.Equal("🚀", second.Icon);
        Assert.Equal("red", second.Color);
        Assert.True(second.Position > app.Workspace.Position);
        Assert.Equal([app.Workspace.Id, second.Id], app.Store.OrderedWorkspaces().Select(w => w.Id));
        Assert.Equal(app.Clock.Now, second.CreatedAt);
    }

    [Fact]
    public void Create_InvalidColor_FallsBackToDefault()
    {
        var app = new TestApp();
        Assert.Equal("blue", app.Workspaces.Create("W", color: "not-a-color").Color);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankName_Throws(string name)
    {
        var app = new TestApp();
        Assert.Throws<ArgumentException>(() => app.Workspaces.Create(name));
    }

    [Fact]
    public void Rename_ChangesName_AndBlankIsIgnored()
    {
        var app = new TestApp();
        app.Workspaces.Rename(app.Workspace, " Renamed ");
        Assert.Equal("Renamed", app.Store.FindWorkspace(app.Workspace.Id)!.Name);
        app.Workspaces.Rename(app.Store.FindWorkspace(app.Workspace.Id)!, "  ");
        Assert.Equal("Renamed", app.Store.FindWorkspace(app.Workspace.Id)!.Name);
    }

    [Fact]
    public void Duplicate_CopiesBoardsListsAndCardsWithNewIds()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card A");
        app.Cards.AddChecklist(card, "Steps");
        app.Cards.ToggleLabel(app.Card(card.Id), app.LabelId("Bug"));
        app.Boards.ToggleFavorite(app.CurrentBoard());
        var second = app.Boards.Create(app.Workspace.Id, "Second board");

        var copy = app.Workspaces.Duplicate(app.Store.FindWorkspace(app.Workspace.Id)!);

        Assert.Equal("Test workspace (copy)", copy.Name);
        Assert.NotEqual(app.Workspace.Id, copy.Id);
        var boards = app.Store.BoardsIn(copy.Id);
        Assert.Equal(["Test board", "Second board"], boards.Select(b => b.Name));
        Assert.DoesNotContain(boards, b => b.Id == app.Board.Id || b.Id == second.Id);
        Assert.True(boards[0].IsFavorite);

        var copiedLists = app.Store.ListsOf(boards[0].Id);
        Assert.Equal(Defaults.Lists, copiedLists.Select(l => l.Name));
        Assert.Empty(copiedLists.Select(l => l.Id).Intersect(app.Store.ListsOf(app.Board.Id).Select(l => l.Id)));

        var copiedCard = Assert.Single(app.Store.CardsOf(boards[0].Id));
        Assert.Equal("Card A", copiedCard.Title);
        Assert.NotEqual(card.Id, copiedCard.Id);
        Assert.Equal(copiedLists[1].Id, copiedCard.ListId);
        Assert.NotEqual(app.Card(card.Id).Checklists[0].Id, copiedCard.Checklists[0].Id);
        // The label points at the copied board's label, which has the same name.
        var label = boards[0].FindLabel(Assert.Single(copiedCard.LabelIds));
        Assert.Equal("Bug", label?.Name);
        // Rules were remapped to the copy's own lists.
        Assert.All(boards[0].Rules, r => Assert.Contains(r.TriggerListId, copiedLists.Select(l => l.Id)));
        // Original untouched.
        Assert.Single(app.Store.CardsOf(app.Board.Id));
    }

    [Fact]
    public void Duplicate_SkipsArchivedBoards()
    {
        var app = new TestApp();
        var archived = app.Boards.Create(app.Workspace.Id, "Old");
        app.Boards.Archive(archived);
        var copy = app.Workspaces.Duplicate(app.Workspace);
        Assert.Equal(["Test board"], app.Store.BoardsIn(copy.Id).Select(b => b.Name));
    }

    [Fact]
    public void Archive_ThenRestore_TogglesFlagAndTimestamp()
    {
        var app = new TestApp();
        app.Workspaces.Archive(app.Workspace);
        var w = app.Store.FindWorkspace(app.Workspace.Id)!;
        Assert.True(w.IsArchived);
        Assert.Equal(app.Clock.Now, w.ArchivedAt);
        app.Workspaces.Restore(w);
        w = app.Store.FindWorkspace(app.Workspace.Id)!;
        Assert.False(w.IsArchived);
        Assert.Null(w.ArchivedAt);
    }

    [Fact]
    public void Delete_CascadesToBoardsListsAndCards()
    {
        var app = new TestApp();
        var other = app.Workspaces.Create("Other");
        var keep = app.Boards.Create(other.Id, "Keep");
        app.Cards.Create(app.Store.ListsOf(keep.Id)[0].Id, "Kept card");
        app.AddCard("To Do", "Gone");
        var archivedBoard = app.Boards.Create(app.Workspace.Id, "Archived");
        app.Boards.Archive(archivedBoard);

        app.Workspaces.Delete(app.Store.FindWorkspace(app.Workspace.Id)!);

        Assert.Null(app.Store.FindWorkspace(app.Workspace.Id));
        Assert.Null(app.Store.FindBoard(app.Board.Id));
        Assert.Null(app.Store.FindBoard(archivedBoard.Id));
        Assert.All(app.Store.Lists.Values, l => Assert.Equal(keep.Id, l.BoardId));
        Assert.Equal(["Kept card"], app.Store.Cards.Values.Select(c => c.Title));
    }

    [Fact]
    public void Delete_IsUndoable()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Card");
        Qa.AssertUndoRedo(app, () => app.Workspaces.Delete(app.Store.FindWorkspace(app.Workspace.Id)!));
    }

    [Fact]
    public void Move_ReordersAmongActiveWorkspaces()
    {
        var app = new TestApp();
        var b = app.Workspaces.Create("B");
        var c = app.Workspaces.Create("C");
        app.Workspaces.Move(c, 0);
        Assert.Equal(["C", "Test workspace", "B"], app.Store.OrderedWorkspaces().Select(w => w.Name));
        app.Workspaces.Move(app.Store.FindWorkspace(c.Id)!, 2);
        Assert.Equal(["Test workspace", "B", "C"], app.Store.OrderedWorkspaces().Select(w => w.Name));
        app.Workspaces.Move(app.Store.FindWorkspace(app.Workspace.Id)!, 1);
        Assert.Equal(["B", "Test workspace", "C"], app.Store.OrderedWorkspaces().Select(w => w.Name));
        _ = b;
    }

    [Fact]
    public void EnsureDefaultWorkspace_CreatesSampleDataOnlyOnce()
    {
        var app = new TestApp(withBoard: false);
        Assert.True(app.Workspaces.EnsureDefaultWorkspace());
        var workspace = Assert.Single(app.Store.Workspaces.Values);
        Assert.Equal("Personal", workspace.Name);
        var board = Assert.Single(app.Store.Boards.Values);
        Assert.Equal("Getting Started", board.Name);
        Assert.True(board.IsFavorite);
        Assert.Equal(Defaults.Lists, app.Store.ListsOf(board.Id).Select(l => l.Name));
        Assert.Equal(7, app.Store.CardsOf(board.Id).Count);
        Assert.False(app.Store.CanUndo); // not undoable

        var state = Qa.State(app.Store);
        Assert.False(app.Workspaces.EnsureDefaultWorkspace());
        Assert.Equal(state, Qa.State(app.Store));
    }

    [Fact]
    public void EnsureDefaultWorkspace_WhenAWorkspaceExists_DoesNothing()
    {
        var app = new TestApp();
        Assert.False(app.Workspaces.EnsureDefaultWorkspace());
        Assert.Single(app.Store.Workspaces);
    }

    [Fact]
    public void EnsureDefaultWorkspace_SampleCardsHaveDistinctOrderedPositions()
    {
        var app = new TestApp(withBoard: false);
        app.Workspaces.EnsureDefaultWorkspace();
        var board = app.Store.Boards.Values.Single();
        var todo = app.Store.ListsOf(board.Id)[1];
        Assert.Equal(["Add your own lists and cards", "Try the other views", "Set up my first project"],
            app.Store.CardsIn(todo.Id).Select(c => c.Title));
        Assert.Equal(1, app.Store.CardsOf(board.Id).Min(c => c.Number));
        Assert.Equal(7, app.Store.CardsOf(board.Id).Select(c => c.Number).Distinct().Count());
    }
}
