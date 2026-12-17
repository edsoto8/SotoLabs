using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class DueDateTests
{
    // Tuesday 2026-03-10 09:00.
    private static readonly DateTimeOffset Now = new(2026, 3, 10, 9, 0, 0, TimeSpan.Zero);

    private static TaskCard Due(int? days, TimeOnly? time = null, bool complete = false) => new()
    {
        DueDate = days is { } d ? new DateOnly(2026, 3, 10).AddDays(d) : null,
        DueTime = time,
        IsComplete = complete,
    };

    [Theory]
    [InlineData(null, null, false, DueState.None)]
    [InlineData(-1, null, false, DueState.Overdue)]
    [InlineData(-30, null, false, DueState.Overdue)]
    [InlineData(-1, null, true, DueState.Complete)]
    [InlineData(5, null, true, DueState.Complete)]
    [InlineData(0, null, false, DueState.DueToday)]      // no time = end of day
    [InlineData(0, "23:59", false, DueState.DueToday)]
    [InlineData(0, "09:00", false, DueState.DueToday)]   // due exactly now is not yet overdue
    [InlineData(0, "08:59", false, DueState.Overdue)]    // time already passed today
    [InlineData(1, null, false, DueState.DueSoon)]
    [InlineData(2, null, false, DueState.DueSoon)]
    [InlineData(3, null, false, DueState.Upcoming)]
    [InlineData(40, "10:00", false, DueState.Upcoming)]
    public void State_ClassifiesDueDates(int? days, string? time, bool complete, DueState expected)
    {
        var card = Due(days, time is null ? null : TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture), complete);
        Assert.Equal(expected, DueDates.State(card, Now));
    }

    [Fact]
    public void State_RespectsSoonDays()
    {
        Assert.Equal(DueState.DueSoon, DueDates.State(Due(5), Now, soonDays: 5));
        Assert.Equal(DueState.Upcoming, DueDates.State(Due(1), Now, soonDays: 0));
    }

    [Fact]
    public void State_UsesLocalWallClockOfTheGivenOffset()
    {
        // 2026-03-10 23:30 at UTC-5 is still the 10th locally; a card due the 10th (end of day) is due today, not overdue.
        var lateEvening = new DateTimeOffset(2026, 3, 10, 23, 30, 0, TimeSpan.FromHours(-5));
        Assert.Equal(DueState.DueToday, DueDates.State(Due(0), lateEvening));
        Assert.Equal(DueState.Overdue, DueDates.State(Due(0, new TimeOnly(23, 0)), lateEvening));
    }

    [Fact]
    public void DueMoment_IsEndOfDayWithoutTime()
    {
        Assert.Equal(new DateTime(2026, 3, 10, 23, 59, 59), DueDates.DueMoment(Due(0)));
        Assert.Equal(new DateTime(2026, 3, 10, 14, 30, 0), DueDates.DueMoment(Due(0, new TimeOnly(14, 30))));
        Assert.Null(DueDates.DueMoment(Due(null)));
    }

    [Fact]
    public void IsOverdue_And_Describe()
    {
        Assert.True(DueDates.IsOverdue(Due(-1), Now));
        Assert.False(DueDates.IsOverdue(Due(-1, complete: true), Now));
        Assert.Equal("Overdue", DueDates.Describe(DueState.Overdue));
        Assert.Equal("Due today", DueDates.Describe(DueState.DueToday));
        Assert.Equal("Due soon", DueDates.Describe(DueState.DueSoon));
        Assert.Equal("Upcoming", DueDates.Describe(DueState.Upcoming));
        Assert.Equal("Complete", DueDates.Describe(DueState.Complete));
        Assert.Equal("No due date", DueDates.Describe(DueState.None));
    }

    [Theory]
    [InlineData("2026-03-04", null, "Mar 4")]
    [InlineData("2026-03-04", "14:30", "Mar 4, 2:30 PM")]
    [InlineData("2026-12-25", "09:05", "Dec 25, 9:05 AM")]
    [InlineData("2027-01-02", null, "Jan 2, 2027")]
    [InlineData("2025-11-30", "00:00", "Nov 30, 2025, 12:00 AM")]
    public void Format_ShortLabel(string date, string? time, string expected)
    {
        var d = DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture);
        TimeOnly? t = time is null ? null : TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, DueDates.Format(d, t, new DateOnly(2026, 3, 10)));
    }

    [Theory]
    [InlineData("2026-03-09", "2026-03-09")] // Monday
    [InlineData("2026-03-10", "2026-03-09")]
    [InlineData("2026-03-15", "2026-03-09")] // Sunday belongs to the week that started Monday
    [InlineData("2026-03-16", "2026-03-16")]
    [InlineData("2026-01-01", "2025-12-29")] // across a year boundary
    public void StartOfWeek_IsMonday(string date, string expected)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(DateOnly.Parse(expected, inv), DueDates.StartOfWeek(DateOnly.Parse(date, inv)));
    }

    [Fact]
    public void SetDates_ClearingDueClearsTime()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.SetDates(card, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 12), new TimeOnly(10, 0));
        Assert.Equal(new TimeOnly(10, 0), app.Card(card.Id).DueTime);
        app.Cards.SetDates(app.Card(card.Id), new DateOnly(2026, 3, 1), null, new TimeOnly(10, 0));
        Assert.Null(app.Card(card.Id).DueDate);
        Assert.Null(app.Card(card.Id).DueTime);
        Assert.Equal(new DateOnly(2026, 3, 1), app.Card(card.Id).StartDate);
    }
}
