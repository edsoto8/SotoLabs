using SotoLabs.Projects.Core.ImportExport;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Tests;

/// <summary>Regression tests for defects found in code review.</summary>
public class ReviewFixTests
{
    [Theory]
    [InlineData("javascript:void'@a.co/'+alert(1)")]
    [InlineData("javascript://a.co/%0Aalert(1)")]
    [InlineData("data:text/html,<b>x</b>.co")]
    [InlineData("vbscript:msgbox.co")]
    public void Links_SchemeTextIsNeverTurnedIntoHttps(string input)
    {
        Assert.False(Links.TryNormalize(input, out _));
        Assert.False(Links.IsSafe(input));
        Assert.Null(Links.SafeHref(input));
    }

    [Theory]
    [InlineData("example.com/path", "https://example.com/path")]
    [InlineData("example.com:8080/x", "https://example.com:8080/x")]
    [InlineData("https://example.com", "https://example.com/")]
    public void Links_PlainHostsStillGetHttps(string input, string expected) =>
        Assert.Equal(expected, Links.SafeHref(input));

    [Fact]
    public void ImportedUrlFieldsAreNormalizedOrDropped()
    {
        var source = new TestApp();
        var field = source.Boards.AddField(source.Board, "Docs", CustomFieldType.Url);
        var good = source.AddCard("To Do", "Good");
        var bad = source.AddCard("To Do", "Bad");
        source.Cards.SetCustomField(good, field.Id, "https://example.com/a");
        source.Cards.SetCustomField(bad, field.Id, "https://placeholder.example/");
        var json = ExportService.ExportBoard(source.Store, source.Board.Id)
            .Replace("https://placeholder.example/", "javascript:void'@a.co/'+alert(1)", StringComparison.Ordinal);

        var target = new TestApp(withBoard: false);
        var workspace = target.Workspaces.Create("Imports");
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Contains(preview.Warnings, w => w.Contains("link fields", StringComparison.Ordinal));
        var result = ImportService.ImportAsCopies(target.Store, preview, workspace.Id);

        var cards = target.Store.CardsOf(Assert.Single(result.BoardIds));
        var importedField = target.Store.FindBoard(result.BoardIds[0])!.CustomFields.Single();
        Assert.Equal("https://example.com/a", cards.Single(c => c.Title == "Good").CustomFieldValues[importedField.Id]);
        Assert.False(cards.Single(c => c.Title == "Bad").CustomFieldValues.ContainsKey(importedField.Id));
    }

    [Fact]
    public void Recurrence_AncientNextDateRestartsTomorrowWithoutJunkCards()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Water plants");
        app.Cards.SetRecurrence(card, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = new DateOnly(2026, 3, 11) });
        card.Recurrence!.NextOccurrence = DateOnly.MinValue; // as an imported "recurrence": {} would have it

        for (var i = 0; i < 5; i++) Assert.Empty(RecurrenceService.Run(app.Store));

        Assert.Equal(new DateOnly(2026, 3, 11), card.Recurrence.NextOccurrence);
        Assert.DoesNotContain(app.Store.Cards.Values, c => c.RecurrenceSourceId == card.Id);
    }

    [Fact]
    public void Recurrence_MonthlyOnThe31stDoesNotDriftToThe28th()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Pay rent");
        app.Cards.SetRecurrence(card, new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly, NextOccurrence = new DateOnly(2026, 3, 31) });
        var rule = card.Recurrence!;
        Assert.Equal(31, rule.DayOfMonth);

        var dates = new List<DateOnly>();
        var d = rule.NextOccurrence;
        for (var i = 0; i < 4; i++) dates.Add(d = RecurrenceService.Next(rule, d));
        Assert.Equal([new DateOnly(2026, 4, 30), new DateOnly(2026, 5, 31), new DateOnly(2026, 6, 30), new DateOnly(2026, 7, 31)], dates);

        // Saving the rule again while its next date is shown as the 30th keeps the 31st.
        rule.NextOccurrence = new DateOnly(2026, 4, 30);
        app.Cards.SetRecurrence(card, rule);
        Assert.Equal(31, card.Recurrence!.DayOfMonth);
        // Picking a different day changes it.
        rule.NextOccurrence = new DateOnly(2026, 4, 15);
        app.Cards.SetRecurrence(card, rule);
        Assert.Equal(15, card.Recurrence!.DayOfMonth);
    }

    [Fact]
    public void Undo_IsRefusedWhenItWouldOrphanCardsAddedOutsideTheStep()
    {
        var app = new TestApp();
        var source = app.AddCard("To Do", "Standup");
        var today = app.Lists.Create(app.Board.Id, "Today");
        app.Cards.SetRecurrence(source, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = new DateOnly(2026, 3, 10), TargetListId = today.Id });
        var copy = Assert.Single(RecurrenceService.Run(app.Store)); // not undoable
        Assert.Equal(today.Id, copy.ListId);

        Assert.True(app.Store.Undo()); // the recurrence setting
        Assert.False(app.Store.Undo()); // creating "Today" would leave the copy without a list
        Assert.NotNull(app.Store.HistoryBlockedReason);
        Assert.NotNull(app.Store.FindList(today.Id));
        Assert.All(app.Store.Cards.Values, c => Assert.NotNull(app.Store.FindList(c.ListId)));
    }
}
