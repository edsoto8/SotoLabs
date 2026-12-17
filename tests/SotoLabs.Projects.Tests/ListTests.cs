using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class ListTests
{
    private static List<string> Names(TestApp app) => app.BoardLists.Select(l => l.Name).ToList();

    [Fact]
    public void Create_AppendsAtEnd_AndLogsActivity()
    {
        var app = new TestApp();
        var list = app.Lists.Create(app.Board.Id, "  Archive  ");
        Assert.Equal("Archive", list.Name);
        Assert.Equal(["Backlog", "To Do", "In Progress", "Review", "Done", "Archive"], Names(app));
        Assert.Contains(app.Store.ActivityOf(app.Board.Id), a => a.Action == ActivityAction.ListCreated && a.Entity == "Archive");
    }

    [Theory]
    [InlineData(0, new[] { "New", "Backlog", "To Do", "In Progress", "Review", "Done" })]
    [InlineData(2, new[] { "Backlog", "To Do", "New", "In Progress", "Review", "Done" })]
    [InlineData(5, new[] { "Backlog", "To Do", "In Progress", "Review", "Done", "New" })]
    [InlineData(99, new[] { "Backlog", "To Do", "In Progress", "Review", "Done", "New" })]
    public void Create_AtIndex_InsertsThere(int index, string[] expected)
    {
        var app = new TestApp();
        app.Lists.Create(app.Board.Id, "New", index);
        Assert.Equal(expected, Names(app));
    }

    [Fact]
    public void Create_Invalid_Throws()
    {
        var app = new TestApp();
        Assert.Throws<ArgumentException>(() => app.Lists.Create(app.Board.Id, ""));
        Assert.Throws<ArgumentException>(() => app.Lists.Create("missing", "X"));
    }

    [Fact]
    public void Rename_ChangesName_SameOrBlankIsNoOp()
    {
        var app = new TestApp();
        app.Lists.Rename(app.List("Review"), " QA ");
        Assert.Equal("QA", app.BoardLists[3].Name);
        var label = app.Store.UndoLabel;
        app.Lists.Rename(app.List("QA"), "QA");
        app.Lists.Rename(app.List("QA"), " ");
        Assert.Equal(label, app.Store.UndoLabel);
    }

    [Theory]
    [InlineData("Done", 0, new[] { "Done", "Backlog", "To Do", "In Progress", "Review" })]
    [InlineData("Backlog", 4, new[] { "To Do", "In Progress", "Review", "Done", "Backlog" })]
    [InlineData("Backlog", 2, new[] { "To Do", "In Progress", "Backlog", "Review", "Done" })]
    [InlineData("Review", 1, new[] { "Backlog", "Review", "To Do", "In Progress", "Done" })]
    public void Move_ReordersLists(string name, int index, string[] expected)
    {
        var app = new TestApp();
        app.Lists.Move(app.List(name), index);
        Assert.Equal(expected, Names(app));
        Assert.Equal(index, app.Lists.IndexOf(app.List(name)));
    }

    [Fact]
    public void Duplicate_CopiesActiveCardsAfterSource()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "A");
        app.AddCard("To Do", "B");
        var archived = app.AddCard("To Do", "Archived");
        app.Cards.Archive(archived);
        app.Cards.AddComment(app.Card(a.Id), "hello");
        app.Lists.SetWipLimit(app.List("To Do"), 3);

        var copy = app.Lists.Duplicate(app.List("To Do"));

        Assert.Equal("To Do (copy)", copy.Name);
        Assert.Equal(["Backlog", "To Do", "To Do (copy)", "In Progress", "Review", "Done"], Names(app));
        Assert.Equal(3, copy.WipLimit);
        var copies = app.Store.ActiveCardsIn(copy.Id);
        Assert.Equal(["A", "B"], copies.Select(c => c.Title));
        Assert.DoesNotContain(copies, c => c.Id == a.Id);
        Assert.Empty(copies[0].Comments);
        Assert.Equal([4, 5], copies.Select(c => c.Number));
        Assert.Equal(["A", "B"], app.TitlesIn("To Do"));
    }

    [Fact]
    public void Duplicate_ToAnotherBoard_KeepsNameAndMapsLabels()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        var card = app.AddCard("To Do", "A");
        app.Cards.ToggleLabel(card, app.LabelId("Bug"));
        var copy = app.Lists.Duplicate(app.List("To Do"), other.Id);
        Assert.Equal("To Do", copy.Name);
        Assert.Equal(other.Id, copy.BoardId);
        var copied = Assert.Single(app.Store.CardsIn(copy.Id));
        var otherBoard = app.Store.FindBoard(other.Id)!;
        Assert.Equal("Bug", otherBoard.FindLabel(Assert.Single(copied.LabelIds))?.Name);
    }

    [Fact]
    public void Archive_HidesList_RestoreBringsItBack()
    {
        var app = new TestApp();
        var card = app.AddCard("Review", "In review");
        app.Lists.Archive(app.List("Review"));
        Assert.Equal(["Backlog", "To Do", "In Progress", "Done"], Names(app));
        Assert.DoesNotContain(app.Store.VisibleCardsOf(app.Board.Id), c => c.Id == card.Id);
        var archived = app.Store.ListsOf(app.Board.Id).Single(l => l.Name == "Review");
        Assert.True(archived.IsArchived);
        Assert.Contains(app.Store.ActivityOf(app.Board.Id), a => a.Action == ActivityAction.ListArchived);

        app.Lists.Restore(archived);
        Assert.Equal(Defaults.Lists, Names(app));
        Assert.Contains(app.Store.VisibleCardsOf(app.Board.Id), c => c.Id == card.Id);
        Assert.Contains(app.Store.ActivityOf(app.Board.Id), a => a.Action == ActivityAction.ListRestored);
    }

    [Fact]
    public void Delete_RemovesListAndAllItsCards()
    {
        var app = new TestApp();
        var a = app.AddCard("Review", "A");
        var b = app.AddCard("Review", "B");
        app.Cards.Archive(b);
        var keep = app.AddCard("To Do", "Keep");
        var listId = app.List("Review").Id;
        app.Lists.Delete(app.List("Review"));
        Assert.Null(app.Store.FindList(listId));
        Assert.Null(app.Store.FindCard(a.Id));
        Assert.Null(app.Store.FindCard(b.Id));
        Assert.NotNull(app.Store.FindCard(keep.Id));
    }

    [Fact]
    public void MoveToBoard_MovesCardsAndMapsLabelsByName()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Cards.Create(app.Store.ListsOf(other.Id)[0].Id, "Existing"); // other board now at #2
        var custom = app.Boards.AddLabel(app.CurrentBoard(), "Urgent", "red");
        var card = app.AddCard("Review", "Movable");
        app.Cards.ToggleLabel(card, app.LabelId("Bug"));
        app.Cards.ToggleLabel(app.Card(card.Id), custom.Id);
        var listId = app.List("Review").Id;

        app.Lists.MoveToBoard(app.List("Review"), other.Id);

        var moved = app.Store.FindList(listId)!;
        Assert.Equal(other.Id, moved.BoardId);
        Assert.Equal("Review", app.Store.ListsOf(other.Id)[^1].Name);
        Assert.DoesNotContain(app.BoardLists, l => l.Id == listId);
        var otherBoard = app.Store.FindBoard(other.Id)!;
        var movedCard = app.Card(card.Id);
        Assert.Equal(other.Id, movedCard.BoardId);
        Assert.Equal(2, movedCard.Number);
        Assert.Equal(["Bug", "Urgent"], movedCard.LabelIds.Select(id => otherBoard.FindLabel(id)?.Name));
        Assert.Equal(otherBoard.Labels.Single(l => l.Name == "Bug").Id, movedCard.LabelIds[0]);
        Assert.Equal(9, otherBoard.Labels.Count); // "Urgent" was created on the target
    }

    [Fact]
    public void ToggleCollapsed_IsSavedButNotUndoable()
    {
        var app = new TestApp();
        app.Store.ClearHistory();
        app.Lists.ToggleCollapsed(app.List("To Do"));
        Assert.True(app.List("To Do").IsCollapsed);
        Assert.False(app.Store.CanUndo);
        app.Lists.ToggleCollapsed(app.List("To Do"));
        Assert.False(app.List("To Do").IsCollapsed);
    }

    [Fact]
    public void SetWipLimit_StoresPositiveValues_ZeroClears()
    {
        var app = new TestApp();
        app.Lists.SetWipLimit(app.List("In Progress"), 3);
        Assert.Equal(3, app.List("In Progress").WipLimit);
        app.Lists.SetWipLimit(app.List("In Progress"), 0);
        Assert.Null(app.List("In Progress").WipLimit);
        app.Lists.SetWipLimit(app.List("In Progress"), -2);
        Assert.Null(app.List("In Progress").WipLimit);
    }

    [Fact]
    public void MoveAllCards_ToEmptyList_PreservesOrder()
    {
        var app = new TestApp();
        foreach (var t in new[] { "A", "B", "C", "D", "E" }) app.AddCard("To Do", t);
        var moved = app.Lists.MoveAllCards(app.List("To Do"), app.List("Review").Id);
        Assert.Equal(5, moved);
        Assert.Empty(app.TitlesIn("To Do"));
        Assert.Equal(["A", "B", "C", "D", "E"], app.TitlesIn("Review"));
        var positions = app.Store.ActiveCardsIn(app.List("Review").Id).Select(c => c.Position).ToList();
        Assert.Equal(positions.Count, positions.Distinct().Count());
    }

    [Fact]
    public void MoveAllCards_ManyCards_PreservesOrder()
    {
        var app = new TestApp();
        var titles = Enumerable.Range(1, 40).Select(i => $"Card {i:D2}").ToList();
        foreach (var t in titles) app.AddCard("To Do", t);
        app.Lists.MoveAllCards(app.List("To Do"), app.List("Review").Id);
        Assert.Equal(titles, app.TitlesIn("Review"));
    }

    [Fact]
    public void MoveAllCards_ToNonEmptyList_AppendsAfterExistingInOrder()
    {
        var app = new TestApp();
        app.AddCard("Review", "X");
        foreach (var t in new[] { "A", "B", "C" }) app.AddCard("To Do", t);
        app.Lists.MoveAllCards(app.List("To Do"), app.List("Review").Id);
        Assert.Equal(["X", "A", "B", "C"], app.TitlesIn("Review"));
    }

    [Fact]
    public void MoveAllCards_IntoDone_CompletesEveryCard()
    {
        var app = new TestApp();
        foreach (var t in new[] { "A", "B" }) app.AddCard("To Do", t);
        app.Lists.MoveAllCards(app.List("To Do"), app.List("Done").Id);
        Assert.All(app.Store.ActiveCardsIn(app.List("Done").Id), c => Assert.True(c.IsComplete));
    }

    [Fact]
    public void MoveAllCards_SameList_ReturnsZero()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        Assert.Equal(0, app.Lists.MoveAllCards(app.List("To Do"), app.List("To Do").Id));
    }

    [Fact]
    public void ArchiveAllCards_ArchivesOnlyThatList()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        app.AddCard("To Do", "B");
        app.AddCard("Review", "C");
        Assert.Equal(2, app.Lists.ArchiveAllCards(app.List("To Do")));
        Assert.Empty(app.TitlesIn("To Do"));
        Assert.Equal(2, app.Store.CardsIn(app.List("To Do").Id).Count(c => c.IsArchived));
        Assert.Equal(["C"], app.TitlesIn("Review"));
    }

    [Theory]
    [InlineData(CardSort.TitleAscending, new[] { "alpha", "Bravo", "charlie", "Delta" })]
    [InlineData(CardSort.PriorityDescending, new[] { "Delta", "alpha", "charlie", "Bravo" })]
    [InlineData(CardSort.DueDateAscending, new[] { "Bravo", "charlie", "alpha", "Delta" })]
    [InlineData(CardSort.CreatedNewest, new[] { "Bravo", "alpha", "Delta", "charlie" })]
    [InlineData(CardSort.CreatedOldest, new[] { "charlie", "Delta", "alpha", "Bravo" })]
    [InlineData(CardSort.UpdatedNewest, new[] { "Delta", "Bravo", "alpha", "charlie" })]
    public void SortCards_OrdersOnce(CardSort sort, string[] expected)
    {
        var app = new TestApp();
        // Created in this order, one hour apart: charlie, Delta, alpha, Bravo.
        var charlie = app.AddCard("To Do", "charlie");
        app.Clock.Advance(TimeSpan.FromHours(1));
        var delta = app.AddCard("To Do", "Delta");
        app.Clock.Advance(TimeSpan.FromHours(1));
        var alpha = app.AddCard("To Do", "alpha");
        app.Clock.Advance(TimeSpan.FromHours(1));
        var bravo = app.AddCard("To Do", "Bravo");
        app.Clock.Advance(TimeSpan.FromHours(1));
        // Updated (newest last): charlie (no change), alpha, Bravo, Delta.
        app.Cards.SetPriority(app.Card(alpha.Id), Priority.Medium);
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cards.SetDates(app.Card(bravo.Id), null, new DateOnly(2026, 3, 11), null);
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cards.SetPriority(app.Card(delta.Id), Priority.Critical);
        app.Cards.SetDates(app.Card(delta.Id), null, null, null);
        app.Cards.SetDates(app.Card(alpha.Id), null, new DateOnly(2026, 3, 20), null);
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cards.SetDates(app.Card(charlie.Id), null, new DateOnly(2026, 3, 12), null);
        app.Clock.Advance(TimeSpan.FromHours(1));
        app.Cards.SetPriority(app.Card(charlie.Id), Priority.Low);
        app.Cards.SetPriority(app.Card(delta.Id), Priority.High);
        if (sort == CardSort.UpdatedNewest)
        {
            // Make the update order unambiguous: touch Delta, then Bravo, then alpha, then charlie, newest first = Delta.
            app.Clock.Advance(TimeSpan.FromHours(1));
            app.Cards.SetDescription(app.Card(charlie.Id), "c");
            app.Clock.Advance(TimeSpan.FromHours(1));
            app.Cards.SetDescription(app.Card(alpha.Id), "a");
            app.Clock.Advance(TimeSpan.FromHours(1));
            app.Cards.SetDescription(app.Card(bravo.Id), "b");
            app.Clock.Advance(TimeSpan.FromHours(1));
            app.Cards.SetDescription(app.Card(delta.Id), "d");
        }

        app.Lists.SortCards(app.List("To Do"), sort);

        Assert.Equal(expected, app.TitlesIn("To Do"));
        // Sorting again with the same order is a no-op (no new undo step). Not checked for UpdatedNewest:
        // the sort itself bumps UpdatedAt of the cards it repositions.
        if (sort == CardSort.UpdatedNewest) return;
        var undoLabel = app.Store.UndoLabel;
        var state = Qa.State(app.Store);
        app.Lists.SortCards(app.List("To Do"), sort);
        Assert.Equal(state, Qa.State(app.Store));
        Assert.Equal(undoLabel, app.Store.UndoLabel);
    }
}
