using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class ArchiveTests
{
    [Fact]
    public void ArchivedCard_StaysInStoreButIsNotVisible()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Archive(card);
        Assert.NotNull(app.Store.FindCard(card.Id));
        Assert.Contains(app.Store.CardsIn(app.List("To Do").Id), c => c.Id == card.Id);
        Assert.Empty(app.Store.ActiveCardsIn(app.List("To Do").Id));
        Assert.Empty(app.Store.VisibleCardsOf(app.Board.Id));
        Assert.Contains(app.Store.CardsOf(app.Board.Id), c => c.Id == card.Id);
    }

    [Fact]
    public void ArchiveTwice_IsANoOp()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Archive(card);
        var label = app.Store.UndoLabel;
        var count = app.Store.ActivityOf(app.Board.Id).Count;
        app.Cards.Archive(app.Card(card.Id));
        Assert.Equal(label, app.Store.UndoLabel);
        Assert.Equal(count, app.Store.ActivityOf(app.Board.Id).Count);
    }

    [Fact]
    public void ArchivedList_HidesItsCards_RestoreKeepsOriginalPosition()
    {
        var app = new TestApp();
        app.AddCard("In Progress", "Work");
        app.Lists.Archive(app.List("In Progress"));
        Assert.Equal(4, app.BoardLists.Count);
        Assert.Equal(5, app.Store.ListsOf(app.Board.Id).Count);
        Assert.DoesNotContain(app.Store.VisibleCardsOf(app.Board.Id), c => c.Title == "Work");
        app.Lists.Restore(app.Store.ListsOf(app.Board.Id).Single(l => l.IsArchived));
        Assert.Equal(Defaults.Lists, app.BoardLists.Select(l => l.Name));
    }

    [Fact]
    public void RestoreList_WhosePositionWasTaken_GoesToTheEnd()
    {
        var app = new TestApp();
        var review = app.List("Review");
        app.Lists.Archive(review);
        var position = app.Store.FindList(review.Id)!.Position;
        var newList = app.Lists.Create(app.Board.Id, "Spot taker");
        app.Store.Mutate("collide", scope => scope.Touch(app.Store.FindList(newList.Id)!).Position = position);
        app.Lists.Restore(app.Store.FindList(review.Id)!);
        Assert.Equal("Review", app.BoardLists[^1].Name);
    }

    [Fact]
    public void ArchivedBoard_IsExcludedFromTimeBasedAutomationAndRecurrence()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Recurring");
        app.Cards.SetRecurrence(card, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = new DateOnly(2026, 3, 10) });
        app.Boards.Archive(app.CurrentBoard());
        Assert.Empty(RecurrenceService.Run(app.Store));
    }

    [Fact]
    public void ArchivedWorkspace_IsStillListedForRestore()
    {
        var app = new TestApp();
        app.Workspaces.Archive(app.Workspace);
        Assert.Single(app.Store.OrderedWorkspaces(), w => w.IsArchived);
        Assert.Single(app.Store.BoardsIn(app.Workspace.Id));
    }

    [Fact]
    public void ArchiveUndo_RestoresCardToTheSameSpot()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        var b = app.AddCard("To Do", "B");
        app.AddCard("To Do", "C");
        Qa.AssertUndoRedo(app, () => app.Cards.Archive(b));
        Assert.Equal(["A", "B", "C"], app.TitlesIn("To Do"));
    }
}
