using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class OrderingTests
{
    [Fact]
    public void AfterAndBefore()
    {
        Assert.Equal(Ordering.Step, Ordering.After([]));
        Assert.Equal(Ordering.Step, Ordering.Before([]));
        Assert.Equal(3000 + Ordering.Step, Ordering.After([1000, 3000, 2000]));
        Assert.Equal(-24, Ordering.Before([1000, 3000, 2000]));
    }

    [Fact]
    public void HundredInsertsAtTheSameIndex_RenumberAndKeepOrder()
    {
        var app = new TestApp();
        app.AddCard("To Do", "first");
        app.AddCard("To Do", "last");
        var expected = new List<string> { "first", "last" };
        for (var i = 0; i < 100; i++)
        {
            app.AddCard("To Do", "c" + i, 1);
            expected.Insert(1, "c" + i);
            Assert.Equal(expected, app.TitlesIn("To Do"));
        }
        var positions = app.Store.ActiveCardsIn(app.List("To Do").Id).Select(c => c.Position).ToList();
        Assert.Equal(positions.OrderBy(p => p), positions);
        Assert.Equal(positions.Count, positions.Distinct().Count());
        Assert.All(positions.Zip(positions.Skip(1)), p => Assert.True(p.Second - p.First > 1e-6));
    }

    [Fact]
    public void HundredMovesToTheSameIndex_KeepOrder()
    {
        var app = new TestApp();
        var cards = Enumerable.Range(0, 102).Select(i => app.AddCard("Backlog", "b" + i)).ToList();
        app.AddCard("To Do", "first");
        app.AddCard("To Do", "last");
        var expected = new List<string> { "first", "last" };
        for (var i = 0; i < 100; i++)
        {
            app.Cards.Move(app.Card(cards[i].Id), app.List("To Do").Id, 1);
            expected.Insert(1, "b" + i);
        }
        Assert.Equal(expected, app.TitlesIn("To Do"));
        Assert.Equal(["b100", "b101"], app.TitlesIn("Backlog"));
    }

    [Fact]
    public void Renumbering_IsPartOfTheSameUndoStep()
    {
        var app = new TestApp();
        app.AddCard("To Do", "first");
        app.AddCard("To Do", "last");
        for (var i = 0; i < 40; i++) app.AddCard("To Do", "c" + i, 1);
        // The next insert at index 1 is likely to renumber; undo must restore every sibling exactly.
        for (var i = 0; i < 10; i++)
            Qa.AssertUndoRedo(app, () => app.AddCard("To Do", "x", 1));
    }

    [Fact]
    public void Place_ClampsIndex()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A");
        app.AddCard("To Do", "B");
        app.AddCard("To Do", "Z", 1000);
        app.AddCard("To Do", "_", -1000);
        Assert.Equal(["_", "A", "B", "Z"], app.TitlesIn("To Do"));
    }

    [Fact]
    public void ListsAndBoards_UseTheSameOrdering()
    {
        var app = new TestApp();
        for (var i = 0; i < 60; i++) app.Lists.Create(app.Board.Id, "L" + i, 1);
        var names = app.BoardLists.Select(l => l.Name).ToList();
        Assert.Equal("Backlog", names[0]);
        Assert.Equal("L59", names[1]);
        Assert.Equal("L0", names[60]);
        Assert.Equal("To Do", names[61]);
    }
}
