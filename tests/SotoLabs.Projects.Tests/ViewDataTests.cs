using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Tests;

public class ViewDataTests
{
    // The FakeClock's default: Tuesday 2026-03-10 09:00 (UTC+0).
    private static readonly DateOnly Today = new(2026, 3, 10);

    private static TaskCard Card(string title, DateOnly? start = null, DateOnly? due = null, TimeOnly? time = null) =>
        new() { Title = title, StartDate = start, DueDate = due, DueTime = time };

    // ---------------------------------------------------------- sorting

    [Fact]
    public void Sort_IsStableAndPutsEmptyValuesLastInBothDirections()
    {
        var items = new[] { ("a", (int?)2), ("b", null), ("c", 1), ("d", 2), ("e", null), ("f", 1) };

        var ascending = ViewSort.Sort(items, i => i.Item2, descending: false).Select(i => i.Item1);
        var descending = ViewSort.Sort(items, i => i.Item2, descending: true).Select(i => i.Item1);

        Assert.Equal(["c", "f", "a", "d", "b", "e"], ascending);
        Assert.Equal(["a", "d", "c", "f", "b", "e"], descending);
    }

    [Fact]
    public void Sort_ComparesStringsCaseInsensitively()
    {
        var sorted = ViewSort.Sort(new[] { "banana", "Apple", "cherry", "apple" }, s => s, descending: false);
        Assert.Equal(["Apple", "apple", "banana", "cherry"], sorted);
    }

    // ---------------------------------------------------------- calendar

    [Fact]
    public void MonthRange_StartsOnMondayAndEndsOnSunday()
    {
        // March 2026: the 1st is a Sunday, the 31st a Tuesday.
        var (start, end) = CalendarMath.Range(new DateOnly(2026, 3, 18), CalendarMode.Month);
        Assert.Equal(new DateOnly(2026, 2, 23), start);
        Assert.Equal(new DateOnly(2026, 4, 5), end);
        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, end.DayOfWeek);

        var days = CalendarMath.Days(new DateOnly(2026, 3, 18), CalendarMode.Month);
        Assert.Equal(42, days.Count);
        Assert.Equal(0, days.Count % 7);
    }

    [Fact]
    public void MonthGrid_HasFourWeeksForAFebruaryStartingOnMonday()
    {
        // February 2027 starts on a Monday and has 28 days.
        var days = CalendarMath.Days(new DateOnly(2027, 2, 14), CalendarMode.Month);
        Assert.Equal(28, days.Count);
        Assert.Equal(new DateOnly(2027, 2, 1), days[0]);
        Assert.Equal(new DateOnly(2027, 2, 28), days[^1]);
    }

    [Fact]
    public void WeekRange_IsMondayToSunday()
    {
        var days = CalendarMath.Days(Today, CalendarMode.Week);
        Assert.Equal(7, days.Count);
        Assert.Equal(new DateOnly(2026, 3, 9), days[0]);
        Assert.Equal(new DateOnly(2026, 3, 15), days[^1]);

        // A Sunday belongs to the week that started the Monday before.
        Assert.Equal(new DateOnly(2026, 3, 9), CalendarMath.Days(new DateOnly(2026, 3, 15), CalendarMode.Week)[0]);
    }

    [Fact]
    public void Shift_MovesByMonthOrWeek()
    {
        Assert.Equal(new DateOnly(2026, 2, 1), CalendarMath.Shift(new DateOnly(2026, 3, 31), CalendarMode.Month, -1));
        Assert.Equal(new DateOnly(2027, 1, 1), CalendarMath.Shift(new DateOnly(2026, 12, 15), CalendarMode.Month, 1));
        Assert.Equal(new DateOnly(2026, 3, 17), CalendarMath.Shift(Today, CalendarMode.Week, 1));
        Assert.Equal(new DateOnly(2026, 3, 3), CalendarMath.Shift(Today, CalendarMode.Week, -1));
    }

    [Theory]
    [InlineData("2026-03-10", CalendarMode.Month, "March 2026")]
    [InlineData("2026-03-10", CalendarMode.Week, "Mar 9 – 15, 2026")]
    [InlineData("2026-04-01", CalendarMode.Week, "Mar 30 – Apr 5, 2026")]
    [InlineData("2026-12-30", CalendarMode.Week, "Dec 28, 2026 – Jan 3, 2027")]
    public void Title_IsCultureInvariant(string anchor, CalendarMode mode, string expected)
    {
        Assert.Equal(expected, CalendarMath.Title(DateOnly.Parse(anchor, System.Globalization.CultureInfo.InvariantCulture), mode));
    }

    [Fact]
    public void ByDueDate_GroupsWithinRangeAndOrdersTimedCardsFirst()
    {
        var late = Card("late", due: Today, time: new TimeOnly(17, 0));
        var endOfDay = Card("end of day", due: Today);
        var early = Card("early", due: Today, time: new TimeOnly(8, 30));
        var tomorrow = Card("tomorrow", due: Today.AddDays(1));
        var outside = Card("outside", due: Today.AddDays(30));
        var none = Card("none");

        var byDay = CalendarMath.ByDueDate([late, endOfDay, early, tomorrow, outside, none], Today.AddDays(-1), Today.AddDays(5));

        Assert.Equal(2, byDay.Count);
        Assert.Equal(["early", "late", "end of day"], byDay[Today].Select(c => c.Title));
        Assert.Equal(["tomorrow"], byDay[Today.AddDays(1)].Select(c => c.Title));
    }

    // ---------------------------------------------------------- dashboard

    [Fact]
    public void Dashboard_CountsRealCardsPerStateListLabelAndPriority()
    {
        var app = new TestApp();
        var bug = app.LabelId("Bug");
        var todo = app.List("To Do");
        var doing = app.List("In Progress");
        app.Lists.SetWipLimit(doing, 1);

        var overdue = app.AddCard("To Do", "overdue");
        app.Cards.Edit(overdue, c => { c.DueDate = Today.AddDays(-1); c.Priority = Priority.High; c.LabelIds.Add(bug); });
        var dueToday = app.AddCard("To Do", "due today");
        app.Cards.Edit(dueToday, c => c.DueDate = Today);
        var soon = app.AddCard("In Progress", "soon");
        app.Cards.Edit(soon, c => { c.DueDate = Today.AddDays(2); c.Priority = Priority.Critical; });
        var later = app.AddCard("In Progress", "later");
        app.Cards.Edit(later, c => { c.DueDate = Today.AddDays(3); c.LabelIds.Add(bug); });
        var done = app.AddCard("In Progress", "done");
        app.Cards.Edit(done, c => c.DueDate = Today.AddDays(-5));
        app.Cards.SetComplete(app.Card(done.Id), true);
        app.AddCard("Backlog", "no date");

        var board = app.CurrentBoard();
        var cards = app.Store.VisibleCardsOf(board.Id);
        var stats = DashboardStats.Compute(cards, app.Store.ActiveListsOf(board.Id), board, app.Clock.Now);

        Assert.Equal(6, stats.Total);
        Assert.Equal(1, stats.Completed);
        Assert.Equal(1, stats.Overdue);
        Assert.Equal(2, stats.DueSoon); // due today + within the default 2 "due soon" days
        Assert.Equal(1, stats.NoDueDate);
        Assert.Equal(17, stats.CompletionPercent); // 1 of 6

        Assert.Equal(2, stats.PerList.Single(b => b.Key == todo.Id).Value);
        var doingBar = stats.PerList.Single(b => b.Key == doing.Id);
        Assert.Equal(3, doingBar.Value);
        Assert.Equal(1, doingBar.Limit);
        Assert.True(doingBar.OverLimit);
        Assert.Equal(app.Store.ActiveListsOf(board.Id).Select(l => l.Id), stats.PerList.Select(b => b.Key));

        Assert.Equal(2, stats.PerLabel.Single(b => b.Key == bug).Value);
        Assert.Equal(4, stats.PerLabel.Single(b => b.Key == DashboardStats.NoLabelKey).Value);
        Assert.Equal(1, stats.PerPriority.Single(b => b.Key == "Critical").Value);
        Assert.Equal(1, stats.PerPriority.Single(b => b.Key == "High").Value);
        Assert.Equal(4, stats.PerPriority.Single(b => b.Key == "None").Value);

        int State(DueState s) => stats.PerDueState.Single(b => b.Key == s.ToString()).Value;
        Assert.Equal(1, State(DueState.Overdue));
        Assert.Equal(1, State(DueState.DueToday));
        Assert.Equal(1, State(DueState.DueSoon));
        Assert.Equal(1, State(DueState.Upcoming));
        Assert.Equal(1, State(DueState.Complete));
        Assert.Equal(1, State(DueState.None));
        Assert.Equal(stats.Total, stats.PerDueState.Sum(b => b.Value));
    }

    [Fact]
    public void Dashboard_RespectsTheBoardsDueSoonDays()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "in five days");
        app.Cards.Edit(card, c => c.DueDate = Today.AddDays(5));
        app.Boards.Update(app.CurrentBoard(), b => b.Settings.DueSoonDays = 7);

        var board = app.CurrentBoard();
        var stats = DashboardStats.Compute(app.Store.VisibleCardsOf(board.Id), app.Store.ActiveListsOf(board.Id), board, app.Clock.Now);
        Assert.Equal(1, stats.DueSoon);
    }

    [Fact]
    public void Dashboard_EmptyBoardHasZeroPercent()
    {
        var app = new TestApp();
        var board = app.CurrentBoard();
        var stats = DashboardStats.Compute([], app.Store.ActiveListsOf(board.Id), board, app.Clock.Now);
        Assert.Equal(0, stats.Total);
        Assert.Equal(0, stats.CompletionPercent);
        Assert.Equal(8, stats.CompletedPerWeek.Count);
        Assert.All(stats.CompletedPerWeek, w => Assert.Equal(0, w.Count));
    }

    [Fact]
    public void Dashboard_CompletedAndCreatedPerWeekUseRealTimestamps()
    {
        var app = new TestApp();
        // Created three weeks ago and completed last week.
        app.Clock.Now = app.Clock.Now.AddDays(-21);
        var old = app.AddCard("To Do", "old");
        app.Clock.Now = app.Clock.Now.AddDays(14);
        app.Cards.SetComplete(app.Card(old.Id), true);
        app.Clock.Now = app.Clock.Now.AddDays(7);
        // Created and completed today.
        var fresh = app.AddCard("To Do", "fresh");
        app.Cards.SetComplete(app.Card(fresh.Id), true);
        // Created today, then reopened: not counted as completed.
        var reopened = app.AddCard("To Do", "reopened");
        app.Cards.SetComplete(app.Card(reopened.Id), true);
        app.Cards.SetComplete(app.Card(reopened.Id), false);

        var board = app.CurrentBoard();
        var stats = DashboardStats.Compute(app.Store.VisibleCardsOf(board.Id), app.Store.ActiveListsOf(board.Id), board, app.Clock.Now);

        var weeks = stats.CompletedPerWeek;
        Assert.Equal(8, weeks.Count);
        Assert.Equal(new DateOnly(2026, 3, 9), weeks[^1].WeekStart);
        Assert.Equal(new DateOnly(2026, 1, 19), weeks[0].WeekStart);
        Assert.Equal(1, weeks[^1].Count);
        Assert.Equal(1, weeks[^2].Count);
        Assert.Equal(2, weeks.Sum(w => w.Count));

        var created = stats.CreatedPerWeek;
        Assert.Equal(2, created[^1].Count);
        Assert.Equal(1, created[^4].Count);
        Assert.Equal(3, created.Sum(w => w.Count));
    }

    [Fact]
    public void PerWeek_IgnoresMomentsOutsideTheWindowAndUsesNowsOffset()
    {
        var now = new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.FromHours(2));
        DateTimeOffset[] moments =
        [
            new(2026, 3, 9, 0, 30, 0, TimeSpan.FromHours(2)),  // Monday of this week, local
            new(2026, 3, 8, 23, 0, 0, TimeSpan.Zero),          // Mon 01:00 at +2: this week
            new(2026, 3, 8, 21, 0, 0, TimeSpan.Zero),          // Sun 23:00 at +2: last week
            new(2025, 12, 1, 12, 0, 0, TimeSpan.Zero),          // too old
            new(2026, 3, 20, 12, 0, 0, TimeSpan.Zero),          // in the future
        ];
        var weeks = DashboardStats.PerWeek(moments, now, 4);
        Assert.Equal([0, 0, 1, 2], weeks.Select(w => w.Count));
        Assert.Equal(new DateOnly(2026, 2, 16), weeks[0].WeekStart);
    }

    // ---------------------------------------------------------- timeline

    [Fact]
    public void Span_HandlesMissingAndReversedDates()
    {
        Assert.Null(TimelineMath.Span(Card("none")));
        Assert.Equal((Today, Today), TimelineMath.Span(Card("due", due: Today)));
        Assert.Equal((Today, Today), TimelineMath.Span(Card("start", start: Today)));
        Assert.Equal((Today, Today.AddDays(3)), TimelineMath.Span(Card("both", Today, Today.AddDays(3))));
        Assert.Equal((Today, Today.AddDays(3)), TimelineMath.Span(Card("reversed", Today.AddDays(3), Today)));
    }

    [Theory]
    [InlineData(TimelineZoom.Week)]
    [InlineData(TimelineZoom.Month)]
    [InlineData(TimelineZoom.Quarter)]
    public void FitRange_CoversCardsAndTodayAlignedToWeeks(TimelineZoom zoom)
    {
        var cards = new[] { Card("a", Today.AddDays(-20), Today.AddDays(-15)), Card("b", due: Today.AddDays(40)), Card("c") };

        var (start, end) = TimelineMath.FitRange(cards, Today, zoom);

        Assert.True(start <= Today.AddDays(-20));
        Assert.True(end >= Today.AddDays(40));
        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, end.DayOfWeek);
        Assert.True(end.DayNumber - start.DayNumber + 1 >= TimelineMath.MinDays(zoom));
    }

    [Fact]
    public void FitRange_WithoutCardsShowsAMinimumRangeAroundToday()
    {
        var (start, end) = TimelineMath.FitRange([], Today, TimelineZoom.Month);
        Assert.True(start <= Today && Today <= end);
        Assert.Equal(TimelineMath.MinDays(TimelineZoom.Month), end.DayNumber - start.DayNumber + 1);
    }

    [Fact]
    public void FitRange_CapsVeryWideRangesAndKeepsToday()
    {
        var cards = new[] { Card("ancient", due: Today.AddYears(-6)), Card("far", due: Today.AddYears(6)) };
        var (start, end) = TimelineMath.FitRange(cards, Today, TimelineZoom.Month);
        Assert.True(end.DayNumber - start.DayNumber + 1 <= TimelineMath.MaxDays);
        Assert.True(start <= Today && Today <= end);
        Assert.Equal(DayOfWeek.Monday, start.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, end.DayOfWeek);
    }

    [Fact]
    public void Bar_PositionsAndClipsToTheRange()
    {
        var start = new DateOnly(2026, 3, 2);
        var end = new DateOnly(2026, 3, 29);

        Assert.Equal(new TimelineBar(8, 4, false, false, false), TimelineMath.Bar(Card("in", Today, Today.AddDays(3)), start, end));
        Assert.Equal(new TimelineBar(8, 1, false, false, true), TimelineMath.Bar(Card("one day", due: Today), start, end));
        Assert.Equal(new TimelineBar(0, 3, true, false, false), TimelineMath.Bar(Card("left", new DateOnly(2026, 2, 20), new DateOnly(2026, 3, 4)), start, end));
        Assert.Equal(new TimelineBar(26, 2, false, true, false), TimelineMath.Bar(Card("right", new DateOnly(2026, 3, 28), new DateOnly(2026, 4, 3)), start, end));
        Assert.Null(TimelineMath.Bar(Card("before", due: new DateOnly(2026, 3, 1)), start, end));
        Assert.Null(TimelineMath.Bar(Card("after", start: new DateOnly(2026, 3, 30)), start, end));
        Assert.Null(TimelineMath.Bar(Card("none"), start, end));
    }

    [Fact]
    public void MonthsAndWeeks_CoverTheRangeExactly()
    {
        var start = new DateOnly(2026, 2, 23);
        var end = new DateOnly(2026, 4, 5);
        var total = end.DayNumber - start.DayNumber + 1;

        var months = TimelineMath.Months(start, end);
        Assert.Equal(["Feb 2026", "Mar 2026", "Apr 2026"], months.Select(m => m.Label));
        Assert.Equal([6, 31, 5], months.Select(m => m.Days));
        Assert.Equal(total, months.Sum(m => m.Days));

        var weeks = TimelineMath.Weeks(start, end);
        Assert.Equal(6, weeks.Count);
        Assert.All(weeks, w => Assert.Equal(7, w.Days));
        Assert.All(weeks, w => Assert.Equal(DayOfWeek.Monday, w.Start.DayOfWeek));

        var partial = TimelineMath.Weeks(new DateOnly(2026, 3, 11), new DateOnly(2026, 3, 17));
        Assert.Equal([5, 2], partial.Select(w => w.Days));
    }
}
