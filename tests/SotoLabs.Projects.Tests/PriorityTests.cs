using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class PriorityTests
{
    [Fact]
    public void SetPriority_StoresAndLogsChange()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        Assert.Equal(Priority.None, card.Priority);
        foreach (var p in Enum.GetValues<Priority>().Reverse())
        {
            app.Cards.SetPriority(app.Card(card.Id), p);
            Assert.Equal(p, app.Card(card.Id).Priority);
        }
        var log = app.ActivityOf(card).Where(a => a.Action == ActivityAction.PriorityChanged).Select(a => (a.OldValue, a.NewValue)).ToList();
        Assert.Equal([("None", "Critical"), ("Critical", "High"), ("High", "Medium"), ("Medium", "Low"), ("Low", "None")], log);
    }

    [Fact]
    public void PriorityOrder_IsNoneLowMediumHighCritical()
    {
        Assert.True(Priority.Critical > Priority.High);
        Assert.True(Priority.High > Priority.Medium);
        Assert.True(Priority.Medium > Priority.Low);
        Assert.True(Priority.Low > Priority.None);
    }

    [Fact]
    public void FilterByPriority_AnyOfSelected()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "A");
        var b = app.AddCard("To Do", "B");
        app.AddCard("To Do", "C");
        app.Cards.SetPriority(a, Priority.High);
        app.Cards.SetPriority(b, Priority.Critical);
        var filter = new CardFilter { Priorities = [Priority.High, Priority.Critical] };
        Assert.Equal(["A", "B"], filter.Apply(app.Store, app.CurrentBoard()).Select(c => c.Title));
        filter.Priorities = [Priority.None];
        Assert.Equal(["C"], filter.Apply(app.Store, app.CurrentBoard()).Select(c => c.Title));
    }

    [Fact]
    public void SetPriority_IsUndoable()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        Qa.AssertUndoRedo(app, () => app.Cards.SetPriority(card, Priority.Medium));
    }
}
