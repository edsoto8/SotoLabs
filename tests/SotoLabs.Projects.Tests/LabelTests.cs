using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class LabelTests
{
    [Fact]
    public void DefaultLabels_AreTheEightStandardOnes()
    {
        var app = new TestApp();
        Assert.Equal(["Bug", "Feature", "Enhancement", "Documentation", "Research", "Maintenance", "Testing", "Personal"],
            app.Board.Labels.Select(l => l.Name));
        Assert.All(app.Board.Labels, l => Assert.True(Palette.IsValid(l.Color)));
        Assert.Equal(8, app.Board.Labels.Select(l => l.Id).Distinct().Count());
    }

    [Fact]
    public void AddLabel_TrimsAndValidatesColor()
    {
        var app = new TestApp();
        var label = app.Boards.AddLabel(app.Board, "  Urgent ", "not-a-color");
        Assert.Equal("Urgent", label.Name);
        Assert.Equal("blue", label.Color);
        Assert.Contains(app.CurrentBoard().Labels, l => l.Id == label.Id);
    }

    [Fact]
    public void UpdateLabel_RenamesAndRecolors_UnknownIsIgnored()
    {
        var app = new TestApp();
        var id = app.LabelId("Bug");
        app.Boards.UpdateLabel(app.Board, id, "Defect", "orange");
        var label = app.CurrentBoard().FindLabel(id)!;
        Assert.Equal(("Defect", "orange"), (label.Name, label.Color));
        var state = Qa.State(app.Store);
        app.Boards.UpdateLabel(app.CurrentBoard(), "missing", "x", "red");
        Assert.Equal(state, Qa.State(app.Store));
    }

    [Fact]
    public void DeleteLabel_RemovesFromCardsAndRules()
    {
        var app = new TestApp();
        var bug = app.LabelId("Bug");
        var feature = app.LabelId("Feature");
        var card = app.AddCard("To Do", "A");
        app.Cards.ToggleLabel(card, bug);
        app.Cards.ToggleLabel(app.Card(card.Id), feature);
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.AddLabel, label: bug));

        app.Boards.DeleteLabel(app.CurrentBoard(), bug);

        Assert.Null(app.CurrentBoard().FindLabel(bug));
        Assert.Equal([feature], app.Card(card.Id).LabelIds);
        Assert.DoesNotContain(app.CurrentBoard().Rules, r => r.ActionLabelId == bug);
        Assert.Equal(2, app.CurrentBoard().Rules.Count);
    }

    [Fact]
    public void DeleteLabel_IsUndoable()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.ToggleLabel(card, app.LabelId("Bug"));
        Qa.AssertUndoRedo(app, () => app.Boards.DeleteLabel(app.CurrentBoard(), app.LabelId("Bug")));
    }

    [Fact]
    public void MapLabels_MatchesByNameCaseInsensitive_PrefersSameColor_CreatesMissing()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Boards.UpdateLabel(app.Store.FindBoard(other.Id)!, app.Store.FindBoard(other.Id)!.Labels.Single(l => l.Name == "Bug").Id, "BUG", "lime");
        app.Boards.AddLabel(app.Store.FindBoard(other.Id)!, "bug", "red");
        var source = app.CurrentBoard();
        var target = app.Store.FindBoard(other.Id)!;
        var urgent = app.Boards.AddLabel(source, "Urgent", "pink");
        source = app.CurrentBoard();

        List<string> mapped = [];
        app.Store.Mutate("map", scope => { mapped = CardOps.MapLabels(scope, source, target, [app.LabelId("Bug"), urgent.Id, "ghost"]); });

        target = app.Store.FindBoard(other.Id)!;
        Assert.Equal(2, mapped.Count);
        var bugMatch = target.FindLabel(mapped[0])!;
        Assert.Equal(("bug", "red"), (bugMatch.Name, bugMatch.Color)); // same name and color preferred
        Assert.Equal(("Urgent", "pink"), (target.FindLabel(mapped[1])!.Name, target.FindLabel(mapped[1])!.Color));
    }
}
