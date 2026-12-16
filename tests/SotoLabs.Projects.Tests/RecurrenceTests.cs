using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class RecurrenceTests
{
    private static DateOnly D(string s) => DateOnly.Parse(s, CultureInfo.InvariantCulture);

    private static readonly DateOnly Today = new(2026, 3, 10); // Tuesday

    [Theory]
    [InlineData(RecurrenceFrequency.Daily, 1, "2026-03-10", "2026-03-11")]
    [InlineData(RecurrenceFrequency.Daily, 3, "2026-03-10", "2026-03-13")]
    [InlineData(RecurrenceFrequency.Daily, 0, "2026-03-10", "2026-03-11")] // interval < 1 means 1
    [InlineData(RecurrenceFrequency.EveryNDays, 4, "2026-03-10", "2026-03-14")]
    [InlineData(RecurrenceFrequency.Weekly, 1, "2026-03-10", "2026-03-17")]
    [InlineData(RecurrenceFrequency.Weekly, 2, "2026-03-10", "2026-03-24")]
    [InlineData(RecurrenceFrequency.Monthly, 1, "2026-03-10", "2026-04-10")]
    [InlineData(RecurrenceFrequency.Monthly, 3, "2026-03-10", "2026-06-10")]
    [InlineData(RecurrenceFrequency.Monthly, 1, "2026-01-31", "2026-02-28")]
    [InlineData(RecurrenceFrequency.Monthly, 1, "2026-12-15", "2027-01-15")]
    [InlineData(RecurrenceFrequency.Daily, 1, "2026-12-31", "2027-01-01")]
    public void Next_PerFrequency(RecurrenceFrequency frequency, int interval, string from, string expected)
    {
        var rule = new RecurrenceRule { Frequency = frequency, Interval = interval };
        Assert.Equal(D(expected), RecurrenceService.Next(rule, D(from)));
    }

    [Theory]
    [InlineData("2026-03-10", "2026-03-11")] // Tue → Wed
    [InlineData("2026-03-11", "2026-03-13")] // Wed → Fri
    [InlineData("2026-03-13", "2026-03-16")] // Fri → Mon
    [InlineData("2026-03-15", "2026-03-16")] // Sun → Mon
    public void Next_DaysOfWeek(string from, string expected)
    {
        var rule = new RecurrenceRule { Frequency = RecurrenceFrequency.DaysOfWeek, DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday] };
        Assert.Equal(D(expected), RecurrenceService.Next(rule, D(from)));
    }

    [Fact]
    public void Next_DaysOfWeek_SingleDay_IsAWeekLater_AndEmptyMeansWeekly()
    {
        var single = new RecurrenceRule { Frequency = RecurrenceFrequency.DaysOfWeek, DaysOfWeek = [DayOfWeek.Tuesday] };
        Assert.Equal(D("2026-03-17"), RecurrenceService.Next(single, Today));
        var empty = new RecurrenceRule { Frequency = RecurrenceFrequency.DaysOfWeek };
        Assert.Equal(D("2026-03-17"), RecurrenceService.Next(empty, Today));
    }

    [Fact]
    public void FirstOnOrAfter()
    {
        var rule = new RecurrenceRule { Frequency = RecurrenceFrequency.DaysOfWeek, DaysOfWeek = [DayOfWeek.Friday] };
        Assert.Equal(D("2026-03-13"), RecurrenceService.FirstOnOrAfter(rule, Today));
        Assert.Equal(D("2026-03-13"), RecurrenceService.FirstOnOrAfter(rule, D("2026-03-13")));
        Assert.Equal(Today, RecurrenceService.FirstOnOrAfter(new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly }, Today));
    }

    [Fact]
    public void Describe()
    {
        Assert.Equal("Every day", RecurrenceService.Describe(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily }));
        Assert.Equal("Every 2 weeks", RecurrenceService.Describe(new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, Interval = 2 }));
        Assert.Equal("Every month", RecurrenceService.Describe(new RecurrenceRule { Frequency = RecurrenceFrequency.Monthly }));
        Assert.Equal("Every 5 days", RecurrenceService.Describe(new RecurrenceRule { Frequency = RecurrenceFrequency.EveryNDays, Interval = 5 }));
        Assert.Equal("Every Mon, Fri, Sun", RecurrenceService.Describe(new RecurrenceRule
        {
            Frequency = RecurrenceFrequency.DaysOfWeek,
            DaysOfWeek = [DayOfWeek.Sunday, DayOfWeek.Friday, DayOfWeek.Monday],
        }));
    }

    [Fact]
    public void OccurrenceId_IsDeterministicAndDistinct()
    {
        Assert.Equal(RecurrenceService.OccurrenceId("src", Today), RecurrenceService.OccurrenceId("src", Today));
        Assert.NotEqual(RecurrenceService.OccurrenceId("src", Today), RecurrenceService.OccurrenceId("src", Today.AddDays(1)));
        Assert.NotEqual(RecurrenceService.OccurrenceId("src", Today), RecurrenceService.OccurrenceId("other", Today));
        Assert.StartsWith("r-", RecurrenceService.OccurrenceId("src", Today));
        Assert.DoesNotContain('/', RecurrenceService.OccurrenceId("src", Today));
        Assert.DoesNotContain('+', RecurrenceService.OccurrenceId("src", Today));
    }

    private static (TestApp App, TaskCard Source) Recurring(RecurrenceRule rule, string list = "To Do")
    {
        var app = new TestApp();
        var source = app.AddCard(list, "Water plants");
        app.Cards.SetDescription(source, "Weekly chore");
        var cl = app.Cards.AddChecklist(app.Card(source.Id), "Steps");
        var item = app.Cards.AddItem(app.Card(source.Id), cl.Id, "Fill can")!;
        app.Cards.ToggleItem(app.Card(source.Id), cl.Id, item.Id);
        app.Cards.AddComment(app.Card(source.Id), "a comment");
        app.Cards.SetDates(app.Card(source.Id), null, Today.AddDays(-7), new TimeOnly(18, 0));
        app.Cards.SetComplete(app.Card(source.Id), true);
        app.Cards.SetRecurrence(app.Card(source.Id), rule);
        return (app, app.Card(source.Id));
    }

    [Fact]
    public void Run_CreatesOneCardForTheDueOccurrence_Reset()
    {
        var (app, source) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        var undoLabel = app.Store.UndoLabel;

        var created = Assert.Single(RecurrenceService.Run(app.Store));

        Assert.Equal(RecurrenceService.OccurrenceId(source.Id, Today), created.Id);
        Assert.Equal("Water plants", created.Title);
        Assert.Equal("Weekly chore", created.Description);
        Assert.Equal(source.Id, created.RecurrenceSourceId);
        Assert.Equal(Today, created.OccurrenceDate);
        Assert.Equal(Today, created.DueDate);
        Assert.Equal(new TimeOnly(18, 0), created.DueTime);
        Assert.False(created.IsComplete);
        Assert.Null(created.CompletedAt);
        Assert.Null(created.Recurrence);
        Assert.Empty(created.Comments);
        var item = Assert.Single(Assert.Single(created.Checklists).Items);
        Assert.False(item.IsComplete);
        Assert.Null(item.CompletedAt);
        Assert.Equal(["Water plants", "Water plants"], app.TitlesIn("To Do")); // appended to the source's list
        Assert.NotEqual(source.Number, created.Number);
        Assert.Equal(D("2026-03-11"), app.Card(source.Id).Recurrence!.NextOccurrence);
        Assert.Contains(app.Store.ActivityOf(app.Board.Id), a => a.Action == ActivityAction.RecurringCardCreated && a.CardId == created.Id && a.NewValue == "2026-03-10");
        Assert.Equal(undoLabel, app.Store.UndoLabel); // not undoable
        // The source card's own checklist is untouched.
        Assert.True(app.Card(source.Id).Checklists[0].Items[0].IsComplete);
    }

    [Fact]
    public void Run_Twice_CreatesNoDuplicates()
    {
        var (app, _) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        Assert.Single(RecurrenceService.Run(app.Store));
        Assert.Empty(RecurrenceService.Run(app.Store));
        Assert.Equal(2, app.Store.CardsOf(app.Board.Id).Count);
    }

    [Fact]
    public void Run_WhenOccurrenceAlreadyExists_DoesNotDuplicate_EvenIfNextOccurrenceWasReset()
    {
        // E.g. a second tab, or a restored backup, still has the old NextOccurrence.
        var (app, source) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        RecurrenceService.Run(app.Store);
        app.Cards.SetRecurrence(app.Card(source.Id), new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        Assert.Empty(RecurrenceService.Run(app.Store));
        Assert.Equal(2, app.Store.CardsOf(app.Board.Id).Count);
        Assert.Equal(D("2026-03-11"), app.Card(source.Id).Recurrence!.NextOccurrence);
    }

    [Fact]
    public void Run_NotYetDue_DoesNothing()
    {
        var (app, _) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today.AddDays(1) });
        Assert.Empty(RecurrenceService.Run(app.Store));
    }

    [Theory]
    [InlineData(RecurrenceFrequency.Daily, "2026-02-01", "2026-03-10", "2026-03-11")]
    [InlineData(RecurrenceFrequency.Weekly, "2026-02-03", "2026-03-10", "2026-03-17")]
    [InlineData(RecurrenceFrequency.Weekly, "2026-02-04", "2026-03-04", "2026-03-11")]
    [InlineData(RecurrenceFrequency.Monthly, "2025-06-15", "2026-02-15", "2026-03-15")]
    [InlineData(RecurrenceFrequency.EveryNDays, "2026-01-01", "2026-03-07", "2026-03-12")]
    public void Run_AfterManyMissedOccurrences_CreatesOnlyTheLatest(RecurrenceFrequency frequency, string next, string expectedOccurrence, string expectedNext)
    {
        var interval = frequency == RecurrenceFrequency.EveryNDays ? 5 : 1;
        var (app, source) = Recurring(new RecurrenceRule { Frequency = frequency, Interval = interval, NextOccurrence = D(next) });

        var created = Assert.Single(RecurrenceService.Run(app.Store));

        Assert.Equal(D(expectedOccurrence), created.OccurrenceDate);
        Assert.Equal(D(expectedOccurrence), created.DueDate);
        var advanced = app.Card(source.Id).Recurrence!.NextOccurrence;
        Assert.Equal(D(expectedNext), advanced);
        Assert.True(advanced > Today);
        Assert.Empty(RecurrenceService.Run(app.Store));
    }

    [Fact]
    public void Run_DaysOfWeek_CatchUp()
    {
        var (app, source) = Recurring(new RecurrenceRule
        {
            Frequency = RecurrenceFrequency.DaysOfWeek,
            DaysOfWeek = [DayOfWeek.Monday, DayOfWeek.Thursday],
            NextOccurrence = D("2026-02-02"),
        });
        var created = Assert.Single(RecurrenceService.Run(app.Store));
        Assert.Equal(D("2026-03-09"), created.OccurrenceDate);
        Assert.Equal(D("2026-03-12"), app.Card(source.Id).Recurrence!.NextOccurrence);
    }

    [Fact]
    public void Run_OnSuccessiveDays_CreatesOnePerDay()
    {
        var (app, source) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        RecurrenceService.Run(app.Store);
        app.Clock.Advance(TimeSpan.FromDays(1));
        var second = Assert.Single(RecurrenceService.Run(app.Store));
        Assert.Equal(Today.AddDays(1), second.OccurrenceDate);
        app.Clock.Advance(TimeSpan.FromHours(10));
        Assert.Empty(RecurrenceService.Run(app.Store)); // same day (19:00)
        Assert.Equal(3, app.Store.CardsOf(app.Board.Id).Count(c => c.RecurrenceSourceId == source.Id || c.Id == source.Id));
    }

    [Fact]
    public void Run_IgnoresArchivedSourceAndDisabledRule()
    {
        var (app, source) = Recurring(new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        app.Cards.Archive(source);
        Assert.Empty(RecurrenceService.Run(app.Store));
        app.Cards.Restore(app.Card(source.Id));
        app.Cards.SetRecurrence(app.Card(source.Id), new RecurrenceRule { Enabled = false, Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today });
        Assert.Empty(RecurrenceService.Run(app.Store));
    }

    [Fact]
    public void Run_HonorsTargetList()
    {
        var app = new TestApp();
        var source = app.AddCard("To Do", "Recurring");
        app.Cards.SetRecurrence(source, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, NextOccurrence = Today, TargetListId = app.List("Backlog").Id });
        var created = Assert.Single(RecurrenceService.Run(app.Store));
        Assert.Equal(app.List("Backlog").Id, created.ListId);
        Assert.Equal(["Recurring"], app.TitlesIn("Backlog"));
    }

    [Fact]
    public void Run_TargetListArchivedOrOnAnotherBoard_FallsBackToSourceList()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        var a = app.AddCard("To Do", "A");
        var b = app.AddCard("Review", "B");
        app.Cards.SetRecurrence(a, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today, TargetListId = app.List("Backlog").Id });
        app.Cards.SetRecurrence(b, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today, TargetListId = app.Store.ListsOf(other.Id)[0].Id });
        app.Lists.Archive(app.List("Backlog"));
        var created = RecurrenceService.Run(app.Store);
        Assert.Equal(2, created.Count);
        Assert.Equal(app.List("To Do").Id, created.Single(c => c.Title == "A").ListId);
        Assert.Equal(app.List("Review").Id, created.Single(c => c.Title == "B").ListId);
        Assert.Empty(app.Store.CardsOf(other.Id));
    }

    [Fact]
    public void Run_GeneratedCardInDoneList_IsStillIncomplete()
    {
        var app = new TestApp();
        var source = app.AddCard("To Do", "Recurring");
        app.Cards.SetRecurrence(source, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today, TargetListId = app.List("Done").Id });
        var created = Assert.Single(RecurrenceService.Run(app.Store));
        Assert.False(app.Card(created.Id).IsComplete);
    }

    [Fact]
    public void DuplicatingABoard_RemapsRecurrenceTargetList()
    {
        var app = new TestApp();
        var source = app.AddCard("To Do", "Recurring");
        app.Cards.SetRecurrence(source, new RecurrenceRule { Frequency = RecurrenceFrequency.Daily, NextOccurrence = Today, TargetListId = app.List("Backlog").Id });
        var copy = app.Boards.Duplicate(app.Board);
        var copiedCard = app.Store.CardsOf(copy.Id).Single();
        Assert.Equal(app.Store.ListsOf(copy.Id)[0].Id, copiedCard.Recurrence!.TargetListId);
    }
}
