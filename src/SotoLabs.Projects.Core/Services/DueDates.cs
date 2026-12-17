using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.Services;

public enum DueState
{
    /// <summary>No due date.</summary>
    None,
    Complete,
    Overdue,
    DueToday,
    DueSoon,
    Upcoming,
}

/// <summary>
/// Due-date rules. Dates are calendar dates in the user's local time zone; a due date without a time
/// is due at the end of that day.
/// </summary>
public static class DueDates
{
    /// <summary>The local wall-clock moment the card is due, or null.</summary>
    public static DateTime? DueMoment(TaskCard card) =>
        card.DueDate is { } date
            ? date.ToDateTime(card.DueTime ?? new TimeOnly(23, 59, 59))
            : null;

    public static DueState State(TaskCard card, DateTimeOffset now, int soonDays = 2)
    {
        if (card.DueDate is not { } due) return DueState.None;
        if (card.IsComplete) return DueState.Complete;
        var local = now.DateTime;
        var today = DateOnly.FromDateTime(local);
        if (DueMoment(card) < local) return DueState.Overdue;
        if (due == today) return DueState.DueToday;
        if (due.DayNumber - today.DayNumber <= soonDays) return DueState.DueSoon;
        return DueState.Upcoming;
    }

    public static bool IsOverdue(TaskCard card, DateTimeOffset now) => State(card, now) == DueState.Overdue;

    public static string Describe(DueState state) => state switch
    {
        DueState.Complete => "Complete",
        DueState.Overdue => "Overdue",
        DueState.DueToday => "Due today",
        DueState.DueSoon => "Due soon",
        DueState.Upcoming => "Upcoming",
        _ => "No due date",
    };

    /// <summary>Short label such as "Mar 4" or "Mar 4, 2:30 PM" (adds the year when it differs).</summary>
    public static string Format(DateOnly date, TimeOnly? time, DateOnly today)
    {
        var text = date.Year == today.Year
            ? date.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)
            : date.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);
        return time is { } t ? $"{text}, {t.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture)}" : text;
    }

    /// <summary>Start of the week (Monday) containing <paramref name="date"/>.</summary>
    public static DateOnly StartOfWeek(DateOnly date)
    {
        var offset = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-offset);
    }
}
