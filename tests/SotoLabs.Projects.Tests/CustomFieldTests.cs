using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class CustomFieldTests
{
    [Fact]
    public void AddField_TrimsNameAndOptions_BlankNameUsesType()
    {
        var app = new TestApp();
        var dropdown = app.Boards.AddField(app.Board, " Env ", CustomFieldType.Dropdown, [" Prod ", "", "Prod", "Dev"], showOnCard: true);
        Assert.Equal("Env", dropdown.Name);
        Assert.Equal(["Prod", "Dev"], dropdown.Options);
        Assert.True(dropdown.ShowOnCard);
        var number = app.Boards.AddField(app.CurrentBoard(), "", CustomFieldType.Number);
        Assert.Equal("Number", number.Name);
        Assert.Equal(["Env", "Number"], app.CurrentBoard().CustomFields.Select(f => f.Name));
    }

    [Fact]
    public void UpdateAndMoveField()
    {
        var app = new TestApp();
        var a = app.Boards.AddField(app.Board, "A", CustomFieldType.Dropdown, ["x"]);
        app.Boards.AddField(app.CurrentBoard(), "B", CustomFieldType.Text);
        app.Boards.AddField(app.CurrentBoard(), "C", CustomFieldType.Text);
        app.Boards.UpdateField(app.CurrentBoard(), a.Id, "A2", ["y", "z"], true);
        var updated = app.CurrentBoard().FindField(a.Id)!;
        Assert.Equal("A2", updated.Name);
        Assert.Equal(["y", "z"], updated.Options);
        Assert.True(updated.ShowOnCard);
        app.Boards.MoveField(app.CurrentBoard(), a.Id, 2);
        Assert.Equal(["B", "C", "A2"], app.CurrentBoard().CustomFields.Select(f => f.Name));
        app.Boards.MoveField(app.CurrentBoard(), a.Id, 0);
        Assert.Equal(["A2", "B", "C"], app.CurrentBoard().CustomFields.Select(f => f.Name));
    }

    [Fact]
    public void SetCustomField_SetsAndClears()
    {
        var app = new TestApp();
        var field = app.Boards.AddField(app.Board, "Points", CustomFieldType.Number);
        var card = app.AddCard("To Do", "A");
        app.Cards.SetCustomField(card, field.Id, "8");
        Assert.Equal("8", app.Card(card.Id).CustomFieldValues[field.Id]);
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "13");
        Assert.Equal("13", app.Card(card.Id).CustomFieldValues[field.Id]);
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "");
        Assert.False(app.Card(card.Id).CustomFieldValues.ContainsKey(field.Id));
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, "1");
        app.Cards.SetCustomField(app.Card(card.Id), field.Id, null);
        Assert.Empty(app.Card(card.Id).CustomFieldValues);
        var changes = app.ActivityOf(card).Where(a => a.Action == ActivityAction.CustomFieldChanged).Select(a => (a.OldValue, a.NewValue)).ToList();
        Assert.Equal([(null, "8"), ("8", "13"), ("13", null), (null, "1"), ("1", null)], changes);
    }

    [Fact]
    public void DeleteField_RemovesValuesFromCards()
    {
        var app = new TestApp();
        var field = app.Boards.AddField(app.Board, "Points", CustomFieldType.Number);
        var other = app.Boards.AddField(app.CurrentBoard(), "Sprint", CustomFieldType.Text);
        var card = app.AddCard("To Do", "A");
        app.Cards.SetCustomField(card, field.Id, "8");
        app.Cards.SetCustomField(app.Card(card.Id), other.Id, "S1");
        app.Boards.DeleteField(app.CurrentBoard(), field.Id);
        Assert.Null(app.CurrentBoard().FindField(field.Id));
        Assert.Equal([other.Id], app.Card(card.Id).CustomFieldValues.Keys);
    }

    [Theory]
    [InlineData(CustomFieldType.Number, "5", ">=5", true)]
    [InlineData(CustomFieldType.Number, "4.5", ">=5", false)]
    [InlineData(CustomFieldType.Number, "4", "<5", true)]
    [InlineData(CustomFieldType.Number, "5", ">5", false)]
    [InlineData(CustomFieldType.Number, "5", "<=5", true)]
    [InlineData(CustomFieldType.Number, "2", "=2", true)]
    [InlineData(CustomFieldType.Number, "2", "2", true)]
    [InlineData(CustomFieldType.Number, "", ">1", false)]
    [InlineData(CustomFieldType.Number, "3", "abc", true)]
    [InlineData(CustomFieldType.Date, "2026-02-01", ">=2026-01-01", true)]
    [InlineData(CustomFieldType.Date, "2025-12-31", ">=2026-01-01", false)]
    [InlineData(CustomFieldType.Date, "2026-01-01", "2026-01-01", true)]
    [InlineData(CustomFieldType.Checkbox, "true", "true", true)]
    [InlineData(CustomFieldType.Checkbox, "", "false", true)]
    [InlineData(CustomFieldType.Checkbox, "", "true", false)]
    [InlineData(CustomFieldType.Dropdown, "Prod", "prod", true)]
    [InlineData(CustomFieldType.Dropdown, "Prod", "Dev", false)]
    [InlineData(CustomFieldType.Dropdown, "", "", true)]
    [InlineData(CustomFieldType.Text, "Sprint 12", "sprint", true)]
    [InlineData(CustomFieldType.Text, "Sprint 12", "13", false)]
    [InlineData(CustomFieldType.Text, "", "", true)]
    [InlineData(CustomFieldType.Url, "https://x.com/a", "x.com", true)]
    public void FieldMatches_PerType(CustomFieldType type, string value, string filter, bool expected)
    {
        var field = new CustomFieldDefinition { Type = type };
        Assert.Equal(expected, CardFilter.FieldMatches(field, value, filter));
    }

    [Fact]
    public void SetCustomField_IsUndoable()
    {
        var app = new TestApp();
        var field = app.Boards.AddField(app.Board, "Points", CustomFieldType.Number);
        var card = app.AddCard("To Do", "A");
        Qa.AssertUndoRedo(app, () => app.Cards.SetCustomField(card, field.Id, "5"));
    }
}
