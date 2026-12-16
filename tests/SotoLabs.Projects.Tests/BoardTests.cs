using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class BoardTests
{
    [Fact]
    public void Create_DefaultsToBasicTemplate_WithDoneRules()
    {
        var app = new TestApp();
        var lists = app.Store.ListsOf(app.Board.Id);
        Assert.Equal(Defaults.Lists, lists.Select(l => l.Name));
        Assert.Equal(2, app.Board.Rules.Count);
        var done = lists[^1].Id;
        Assert.Contains(app.Board.Rules, r => r.Trigger == RuleTrigger.CardEntersList && r.TriggerListId == done && r.Action == RuleAction.MarkComplete);
        Assert.Contains(app.Board.Rules, r => r.Trigger == RuleTrigger.CardLeavesList && r.TriggerListId == done && r.Action == RuleAction.MarkIncomplete);
        Assert.Equal(1, app.Board.NextCardNumber);
    }

    [Fact]
    public void Create_UnknownWorkspace_Throws()
    {
        var app = new TestApp();
        Assert.Throws<ArgumentException>(() => app.Boards.Create("nope", "Board"));
        Assert.Throws<ArgumentException>(() => app.Boards.Create(app.Workspace.Id, " "));
    }

    [Fact]
    public void Create_UnknownTemplate_FallsBackToBasic()
    {
        var app = new TestApp();
        var board = app.Boards.Create(app.Workspace.Id, "B", "no-such-template");
        Assert.Equal(Defaults.Lists, app.Store.ListsOf(board.Id).Select(l => l.Name));
    }

    [Fact]
    public void Create_IsAppendedAfterExistingBoards()
    {
        var app = new TestApp();
        var b = app.Boards.Create(app.Workspace.Id, "Second");
        Assert.Equal(["Test board", "Second"], app.Store.BoardsIn(app.Workspace.Id).Select(x => x.Name));
        Assert.True(b.Position > app.Board.Position);
    }

    [Fact]
    public void Rename_TrimsAndIgnoresBlankOrSame()
    {
        var app = new TestApp();
        app.Boards.Rename(app.Board, "  New name ");
        Assert.Equal("New name", app.CurrentBoard().Name);
        var undoLabel = app.Store.UndoLabel;
        app.Boards.Rename(app.CurrentBoard(), "New name");
        app.Boards.Rename(app.CurrentBoard(), "   ");
        Assert.Equal("New name", app.CurrentBoard().Name);
        Assert.Equal(undoLabel, app.Store.UndoLabel);
    }

    [Fact]
    public void ToggleFavorite_FlipsFlag()
    {
        var app = new TestApp();
        app.Boards.ToggleFavorite(app.Board);
        Assert.True(app.CurrentBoard().IsFavorite);
        app.Boards.ToggleFavorite(app.CurrentBoard());
        Assert.False(app.CurrentBoard().IsFavorite);
    }

    [Fact]
    public void Archive_ThenRestore()
    {
        var app = new TestApp();
        app.Boards.Archive(app.Board);
        Assert.True(app.CurrentBoard().IsArchived);
        Assert.Equal(app.Clock.Now, app.CurrentBoard().ArchivedAt);
        app.Boards.Restore(app.CurrentBoard());
        Assert.False(app.CurrentBoard().IsArchived);
        Assert.Null(app.CurrentBoard().ArchivedAt);
        Assert.Equal(app.Workspace.Id, app.CurrentBoard().WorkspaceId);
    }

    [Fact]
    public void Delete_RemovesListsAndCards_ButNotOtherBoards()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        var archivedCard = app.AddCard("Backlog", "B");
        app.Cards.Archive(archivedCard);
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Cards.Create(app.Store.ListsOf(other.Id)[0].Id, "Other card");

        app.Boards.Delete(app.CurrentBoard());

        Assert.Null(app.Store.FindBoard(app.Board.Id));
        Assert.DoesNotContain(app.Store.Lists.Values, l => l.BoardId == app.Board.Id);
        Assert.DoesNotContain(app.Store.Cards.Values, c => c.BoardId == app.Board.Id);
        Assert.Single(app.Store.CardsOf(other.Id));
        Assert.Equal(5, app.Store.ListsOf(other.Id).Count);
    }

    [Fact]
    public void Delete_DropsTheBoardsActivity()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        Assert.NotEmpty(app.Store.ActivityOf(app.Board.Id));
        app.Boards.Delete(app.CurrentBoard());
        // ProjectStore.DropActivity exists for exactly this; otherwise activity of deleted boards is kept (and persisted) forever.
        Assert.Empty(app.Store.ActivityOf(app.Board.Id));
    }

    [Fact]
    public void Duplicate_GivesNewIds_AndRemapsRulesToNewLists()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        app.Cards.AddChecklist(card, "CL");
        app.Cards.AddComment(app.Card(card.Id), "comment");
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.MoveToList, app.List("Review").Id, app.List("Done").Id));

        var copy = app.Boards.Duplicate(app.CurrentBoard());

        Assert.Equal("Test board (copy)", copy.Name);
        Assert.NotEqual(app.Board.Id, copy.Id);
        Assert.False(copy.IsFavorite);
        var oldLists = app.Store.ListsOf(app.Board.Id).Select(l => l.Id).ToHashSet();
        var newLists = app.Store.ListsOf(copy.Id);
        Assert.Equal(Defaults.Lists, newLists.Select(l => l.Name));
        Assert.DoesNotContain(newLists, l => oldLists.Contains(l.Id));

        Assert.Equal(3, copy.Rules.Count);
        Assert.DoesNotContain(copy.Rules, r => app.CurrentBoard().Rules.Any(o => o.Id == r.Id));
        Assert.All(copy.Rules, r => Assert.Contains(r.TriggerListId, newLists.Select(l => l.Id)));
        var move = copy.Rules.Single(r => r.Action == RuleAction.MoveToList);
        Assert.Equal(newLists.Single(l => l.Name == "Review").Id, move.TriggerListId);
        Assert.Equal(newLists.Single(l => l.Name == "Done").Id, move.ActionListId);
        // Labels keep their ids in a board copy (they are board-scoped), so card labels still resolve.
        Assert.Equal(app.CurrentBoard().Labels.Select(l => l.Name), copy.Labels.Select(l => l.Name));

        var copiedCard = Assert.Single(app.Store.CardsOf(copy.Id));
        Assert.NotEqual(card.Id, copiedCard.Id);
        Assert.Equal(newLists.Single(l => l.Name == "To Do").Id, copiedCard.ListId);
        Assert.NotEqual(app.Card(card.Id).Checklists[0].Id, copiedCard.Checklists[0].Id);
        Assert.Equal(copy.Id, copiedCard.BoardId);
    }

    [Fact]
    public void Duplicate_RulesFireOnTheCopy()
    {
        var app = new TestApp();
        var copy = app.Boards.Duplicate(app.Board);
        var lists = app.Store.ListsOf(copy.Id);
        var card = app.Cards.Create(lists[0].Id, "X");
        app.Cards.Move(card, lists[^1].Id, 0);
        Assert.True(app.Card(card.Id).IsComplete);
    }

    [Fact]
    public void Duplicate_WithoutCards_CopiesOnlyStructure()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Card");
        var copy = app.Boards.Duplicate(app.Board, includeCards: false);
        Assert.Empty(app.Store.CardsOf(copy.Id));
        Assert.Equal(5, app.Store.ListsOf(copy.Id).Count);
    }

    [Fact]
    public void Duplicate_SkipsArchivedListsAndCards()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Keep");
        var gone = app.AddCard("To Do", "Archived");
        app.Cards.Archive(gone);
        app.Lists.Archive(app.List("Review"));
        var copy = app.Boards.Duplicate(app.Board);
        Assert.Equal(["Backlog", "To Do", "In Progress", "Done"], app.Store.ListsOf(copy.Id).Select(l => l.Name));
        Assert.Equal(["Keep"], app.Store.CardsOf(copy.Id).Select(c => c.Title));
    }

    [Fact]
    public void MoveToWorkspace_MovesAndAppends()
    {
        var app = new TestApp();
        var target = app.Workspaces.Create("Target");
        var existing = app.Boards.Create(target.Id, "Existing");
        app.Boards.MoveToWorkspace(app.Board, target.Id);
        Assert.Equal(target.Id, app.CurrentBoard().WorkspaceId);
        Assert.Empty(app.Store.BoardsIn(app.Workspace.Id));
        Assert.Equal(["Existing", "Test board"], app.Store.BoardsIn(target.Id).Select(b => b.Name));
        Assert.True(app.CurrentBoard().Position > existing.Position);
        Assert.Throws<ArgumentException>(() => app.Boards.MoveToWorkspace(app.CurrentBoard(), "missing"));
    }

    [Fact]
    public void Reorder_PlacesBoardAtIndex()
    {
        var app = new TestApp();
        app.Boards.Create(app.Workspace.Id, "B");
        var c = app.Boards.Create(app.Workspace.Id, "C");
        app.Boards.Reorder(c, 0);
        Assert.Equal(["C", "Test board", "B"], app.Store.BoardsIn(app.Workspace.Id).Select(b => b.Name));
    }

    [Fact]
    public void Describe_RuleIsReadable()
    {
        var app = new TestApp();
        var rule = app.Board.Rules.First(r => r.Trigger == RuleTrigger.CardEntersList);
        Assert.Equal("When a card is moved into “Done”, mark it complete.", BoardService.Describe(app.Board, rule, app.Store));
        var due = Qa.Rule(RuleTrigger.CardCompleted, RuleAction.SetDueInDays, days: 3);
        Assert.Equal("When a card is marked complete, set it due in 3 days.", BoardService.Describe(app.Board, due, app.Store));
    }
}
