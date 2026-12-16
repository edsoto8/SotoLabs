using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class ChecklistTests
{
    private static (TestApp App, TaskCard Card, Checklist List) Setup(params string[] items)
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        var checklist = app.Cards.AddChecklist(card, "Steps");
        foreach (var text in items) app.Cards.AddItem(app.Card(card.Id), checklist.Id, text);
        return (app, app.Card(card.Id), app.Card(card.Id).Checklists.Single(c => c.Id == checklist.Id));
    }

    private static List<string> Items(TestApp app, string cardId, int checklist = 0) =>
        app.Card(cardId).Checklists[checklist].Items.Select(i => i.Text).ToList();

    [Fact]
    public void AddChecklist_TrimsTitle_BlankBecomesDefault()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        Assert.Equal("Steps", app.Cards.AddChecklist(card, "  Steps ").Title);
        Assert.Equal("Checklist", app.Cards.AddChecklist(app.Card(card.Id), " ").Title);
        Assert.Equal(2, app.Card(card.Id).Checklists.Count);
    }

    [Fact]
    public void RenameAndDeleteChecklist()
    {
        var (app, card, checklist) = Setup("a");
        app.Cards.RenameChecklist(card, checklist.Id, " Renamed ");
        Assert.Equal("Renamed", app.Card(card.Id).Checklists[0].Title);
        app.Cards.RenameChecklist(app.Card(card.Id), checklist.Id, " ");
        Assert.Equal("Renamed", app.Card(card.Id).Checklists[0].Title);
        app.Cards.DeleteChecklist(app.Card(card.Id), checklist.Id);
        Assert.Empty(app.Card(card.Id).Checklists);
    }

    [Fact]
    public void DuplicateChecklist_CopiesItemsAsIncompleteWithNewIds()
    {
        var (app, card, checklist) = Setup("a", "b");
        app.Cards.ToggleItem(card, checklist.Id, checklist.Items[0].Id);
        app.Cards.EditItem(app.Card(card.Id), checklist.Id, checklist.Items[1].Id, "b", new DateOnly(2026, 4, 1));
        var source = app.Card(card.Id).Checklists[0];

        var copy = app.Cards.DuplicateChecklist(app.Card(card.Id), source);

        Assert.Equal("Steps (copy)", copy.Title);
        Assert.NotEqual(source.Id, copy.Id);
        Assert.Equal(["a", "b"], copy.Items.Select(i => i.Text));
        Assert.All(copy.Items, i => Assert.False(i.IsComplete));
        Assert.Equal(new DateOnly(2026, 4, 1), copy.Items[1].DueDate);
        Assert.DoesNotContain(copy.Items, i => source.Items.Any(s => s.Id == i.Id));
        Assert.Equal(2, app.Card(card.Id).Checklists.Count);
    }

    [Fact]
    public void Items_AddEditToggleDelete()
    {
        var (app, card, checklist) = Setup();
        Assert.Null(app.Cards.AddItem(card, checklist.Id, "  "));
        Assert.Null(app.Cards.AddItem(card, "missing-checklist", "x"));
        var item = app.Cards.AddItem(card, checklist.Id, "  Write tests ")!;
        Assert.Equal("Write tests", item.Text);

        app.Cards.EditItem(app.Card(card.Id), checklist.Id, item.Id, "Write more tests", new DateOnly(2026, 3, 20));
        var edited = app.Card(card.Id).Checklists[0].Items[0];
        Assert.Equal("Write more tests", edited.Text);
        Assert.Equal(new DateOnly(2026, 3, 20), edited.DueDate);

        app.Cards.ToggleItem(app.Card(card.Id), checklist.Id, item.Id);
        var done = app.Card(card.Id).Checklists[0].Items[0];
        Assert.True(done.IsComplete);
        Assert.Equal(app.Clock.Now, done.CompletedAt);
        app.Cards.ToggleItem(app.Card(card.Id), checklist.Id, item.Id);
        Assert.False(app.Card(card.Id).Checklists[0].Items[0].IsComplete);
        Assert.Null(app.Card(card.Id).Checklists[0].Items[0].CompletedAt);
        var log = app.ActivityOf(card);
        Assert.Contains(log, a => a.Action == ActivityAction.ChecklistItemCompleted && a.Entity == "Write more tests");
        Assert.Contains(log, a => a.Action == ActivityAction.ChecklistItemReopened);

        app.Cards.DeleteItem(app.Card(card.Id), checklist.Id, item.Id);
        Assert.Empty(app.Card(card.Id).Checklists[0].Items);
    }

    [Fact]
    public void ToggleHideCompleted_Flips()
    {
        var (app, card, checklist) = Setup("a");
        app.Cards.ToggleHideCompleted(card, checklist.Id);
        Assert.True(app.Card(card.Id).Checklists[0].HideCompleted);
        app.Cards.ToggleHideCompleted(app.Card(card.Id), checklist.Id);
        Assert.False(app.Card(card.Id).Checklists[0].HideCompleted);
    }

    [Theory]
    [InlineData("a", 0, new[] { "a", "b", "c", "d" })]
    [InlineData("a", 1, new[] { "b", "a", "c", "d" })]
    [InlineData("a", 2, new[] { "b", "c", "a", "d" })]
    [InlineData("a", 3, new[] { "b", "c", "d", "a" })]
    [InlineData("d", 0, new[] { "d", "a", "b", "c" })]
    [InlineData("c", 1, new[] { "a", "c", "b", "d" })]
    [InlineData("b", 99, new[] { "a", "c", "d", "b" })]
    [InlineData("c", -3, new[] { "c", "a", "b", "d" })]
    public void MoveItem_WithinChecklist_PlacesItemAtIndex(string text, int index, string[] expected)
    {
        var (app, card, checklist) = Setup("a", "b", "c", "d");
        var item = checklist.Items.Single(i => i.Text == text);
        app.Cards.MoveItem(card, item.Id, checklist.Id, index);
        Assert.Equal(expected, Items(app, card.Id));
    }

    [Theory]
    [InlineData(0, new[] { "b", "x", "y" })]
    [InlineData(1, new[] { "x", "b", "y" })]
    [InlineData(2, new[] { "x", "y", "b" })]
    [InlineData(50, new[] { "x", "y", "b" })]
    public void MoveItem_AcrossChecklists_PlacesItemAtIndex(int index, string[] expected)
    {
        var (app, card, first) = Setup("a", "b", "c");
        var second = app.Cards.AddChecklist(app.Card(card.Id), "Second");
        app.Cards.AddItem(app.Card(card.Id), second.Id, "x");
        app.Cards.AddItem(app.Card(card.Id), second.Id, "y");
        var b = first.Items[1];
        app.Cards.MoveItem(app.Card(card.Id), b.Id, second.Id, index);
        Assert.Equal(["a", "c"], Items(app, card.Id, 0));
        Assert.Equal(expected, Items(app, card.Id, 1));
        Assert.Equal(b.Id, app.Card(card.Id).Checklists[1].Items.Single(i => i.Text == "b").Id);
    }

    [Fact]
    public void MoveItem_UnknownItemOrChecklist_ChangesNothing()
    {
        var (app, card, checklist) = Setup("a", "b");
        var state = Qa.State(app.Store);
        app.Cards.MoveItem(card, "nope", checklist.Id, 0);
        app.Cards.MoveItem(card, checklist.Items[0].Id, "nope", 0);
        Assert.Equal(state, Qa.State(app.Store));
    }

    [Fact]
    public void ConvertItemToCard_PlacesNewCardAfterSourceAndRemovesItem()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        var b = app.AddCard("To Do", "B");
        app.AddCard("To Do", "C");
        var checklist = app.Cards.AddChecklist(app.Card(b.Id), "Steps");
        var keep = app.Cards.AddItem(app.Card(b.Id), checklist.Id, "keep")!;
        var item = app.Cards.AddItem(app.Card(b.Id), checklist.Id, "Become a card")!;
        app.Cards.EditItem(app.Card(b.Id), checklist.Id, item.Id, "Become a card", new DateOnly(2026, 3, 15));

        var created = app.Cards.ConvertItemToCard(app.Card(b.Id), checklist.Id, item.Id);

        Assert.Equal("Become a card", created.Title);
        Assert.Equal(["A", "B", "Become a card", "C"], app.TitlesIn("To Do"));
        Assert.Equal(new DateOnly(2026, 3, 15), created.DueDate);
        Assert.Equal(4, created.Number);
        Assert.Contains("#2 B", created.Description);
        Assert.False(created.IsComplete);
        Assert.Equal([keep.Id], app.Card(b.Id).Checklists[0].Items.Select(i => i.Id));
    }

    [Fact]
    public void ConvertItemToCard_CompletedItem_CreatesCompletedCard_LastCardGoesToEnd()
    {
        var (app, card, checklist) = Setup("done item");
        app.Cards.ToggleItem(card, checklist.Id, checklist.Items[0].Id);
        var created = app.Cards.ConvertItemToCard(app.Card(card.Id), checklist.Id, checklist.Items[0].Id);
        Assert.True(created.IsComplete);
        Assert.Equal(["Card", "done item"], app.TitlesIn("To Do"));
    }

    [Fact]
    public void ConvertItemToCard_IsOneUndoStep()
    {
        var (app, card, checklist) = Setup("x");
        Qa.AssertUndoRedo(app, () => app.Cards.ConvertItemToCard(card, checklist.Id, checklist.Items[0].Id));
    }

    [Fact]
    public void Progress_CountsAcrossChecklists_AndPercentRounds()
    {
        var card = new TaskCard();
        Assert.Equal((0, 0), card.ChecklistProgress());
        Assert.False(card.HasIncompleteChecklist);
        var one = new Checklist { Items = [new() { IsComplete = true }, new(), new()] };
        var two = new Checklist { Items = [new() { IsComplete = true }, new() { IsComplete = true }, new()] };
        card.Checklists = [one, two, new Checklist()];
        Assert.Equal((3, 6), card.ChecklistProgress());
        Assert.True(card.HasIncompleteChecklist);
        Assert.Equal(33, one.Percent);
        Assert.Equal(67, two.Percent);
        Assert.Equal(0, new Checklist().Percent);
        Assert.Equal(1, one.Done);
        foreach (var i in card.Checklists.SelectMany(c => c.Items)) i.IsComplete = true;
        Assert.Equal(100, one.Percent);
        Assert.False(card.HasIncompleteChecklist);
    }
}
