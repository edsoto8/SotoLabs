using System.Globalization;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.Services;

// Pure helpers behind the Table, Calendar, Dashboard and Timeline views. They only read cards and
// never change them, so the views stay thin and these rules can be unit tested.

/// <summary>Stable sorting with empty values always last (in both directions).</summary>
public static class ViewSort
{
    /// <summary>
    /// Sorts <paramref name="items"/> by <paramref name="key"/>. Equal keys keep their input order, and a null
    /// key (an empty value) always sorts after every non-null key, ascending or descending. Strings compare
    /// case-insensitively with the invariant culture.
    /// </summary>
    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, IComparable?> key, bool descending)
    {
        var keyed = items.Select((item, index) => (Item: item, Key: key(item), Index: index)).ToList();
        keyed.Sort((a, b) =>
        {
            if (a.Key is null || b.Key is null)
            {
                var byNull = (a.Key is null).CompareTo(b.Key is null);
                return byNull != 0 ? byNull : a.Index.CompareTo(b.Index);
            }
            var result = Compare(a.Key, b.Key);
            if (descending) result = -result;
            return result != 0 ? result : a.Index.CompareTo(b.Index);
        });
        return keyed.Select(k => k.Item).ToList();
    }

    public static int Compare(IComparable a, IComparable b)
    {
        if (a is string sa && b is string sb)
        {
            return string.Compare(sa, sb, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);
        }
        if (a.GetType() != b.GetType())
        {
            // Mixed types (should not happen within one column): order by type name for determinism.
            return string.CompareOrdinal(a.GetType().Name, b.GetType().Name);
        }
        return a.CompareTo(b);
    }
}

public enum CalendarMode
{
    Month,
    Week,
}

/// <summary>Calendar grid math. Weeks start on Monday.</summary>
public static class CalendarMath
{
    /// <summary>First and last day shown for the period containing <paramref name="anchor"/>.</summary>
    public static (DateOnly Start, DateOnly End) Range(DateOnly anchor, CalendarMode mode)
    {
        if (mode == CalendarMode.Week)
        {
            var weekStart = DueDates.StartOfWeek(anchor);
            return (weekStart, weekStart.AddDays(6));
        }
        var first = new DateOnly(anchor.Year, anchor.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var start = DueDates.StartOfWeek(first);
        var end = DueDates.StartOfWeek(last).AddDays(6);
        return (start, end);
    }

    /// <summary>The days of the grid for the period: whole Monday-to-Sunday weeks (4 to 6 of them for a month).</summary>
    public static IReadOnlyList<DateOnly> Days(DateOnly anchor, CalendarMode mode)
    {
        var (start, end) = Range(anchor, mode);
        var days = new List<DateOnly>(end.DayNumber - start.DayNumber + 1);
        for (var d = start; d <= end; d = d.AddDays(1)) days.Add(d);
        return days;
    }

    /// <summary>The anchor one period earlier (<paramref name="delta"/> = -1) or later (+1).</summary>
    public static DateOnly Shift(DateOnly anchor, CalendarMode mode, int delta) =>
        mode == CalendarMode.Week
            ? anchor.AddDays(7 * delta)
            : new DateOnly(anchor.Year, anchor.Month, 1).AddMonths(delta);

    /// <summary>Heading such as "March 2026" or "Mar 9 – 15, 2026" / "Mar 30 – Apr 5, 2026" / "Dec 28, 2026 – Jan 3, 2027".</summary>
    public static string Title(DateOnly anchor, CalendarMode mode)
    {
        var c = CultureInfo.InvariantCulture;
        if (mode == CalendarMode.Month) return anchor.ToString("MMMM yyyy", c);
        var (start, end) = Range(anchor, mode);
        if (start.Year != end.Year) return $"{start.ToString("MMM d, yyyy", c)} – {end.ToString("MMM d, yyyy", c)}";
        if (start.Month != end.Month) return $"{start.ToString("MMM d", c)} – {end.ToString("MMM d, yyyy", c)}";
        return $"{start.ToString("MMM d", c)} – {end.ToString("d, yyyy", c)}";
    }

    /// <summary>
    /// Cards grouped by due date (only dates within <paramref name="start"/>..<paramref name="end"/>). Within a
    /// day: cards with a due time first (earliest first), then cards due "end of day", each in input order.
    /// </summary>
    public static Dictionary<DateOnly, List<TaskCard>> ByDueDate(IEnumerable<TaskCard> cards, DateOnly start, DateOnly end)
    {
        var result = new Dictionary<DateOnly, List<TaskCard>>();
        foreach (var card in cards)
        {
            if (card.DueDate is not { } due || due < start || due > end) continue;
            if (!result.TryGetValue(due, out var list)) result[due] = list = [];
            list.Add(card);
        }
        foreach (var key in result.Keys.ToList())
        {
            result[key] = ViewSort.Sort(result[key], c => c.DueTime, descending: false);
        }
        return result;
    }
}

/// <summary>One bar of a dashboard bar chart.</summary>
public sealed record BarItem(string Key, string Name, int Value, string? Color = null, int? Limit = null)
{
    public bool OverLimit => Limit is > 0 && Value > Limit;
}

/// <summary>A count for the week starting on <see cref="WeekStart"/> (a Monday).</summary>
public sealed record WeekCount(DateOnly WeekStart, int Count);

/// <summary>Board statistics computed from a set of cards (normally the filtered, visible cards).</summary>
public sealed class DashboardStats
{
    public int Total { get; init; }
    public int Completed { get; init; }
    public int Overdue { get; init; }
    /// <summary>Incomplete cards due today or within the board's "due soon" days (not overdue).</summary>
    public int DueSoon { get; init; }
    public int NoDueDate { get; init; }
    /// <summary>Whole-number percent of cards that are complete (0 when there are no cards).</summary>
    public int CompletionPercent { get; init; }
    public IReadOnlyList<BarItem> PerList { get; init; } = [];
    public IReadOnlyList<BarItem> PerLabel { get; init; } = [];
    public IReadOnlyList<BarItem> PerPriority { get; init; } = [];
    public IReadOnlyList<BarItem> PerDueState { get; init; } = [];
    public IReadOnlyList<WeekCount> CompletedPerWeek { get; init; } = [];
    public IReadOnlyList<WeekCount> CreatedPerWeek { get; init; } = [];

    /// <summary>Key used for cards without labels in <see cref="PerLabel"/>.</summary>
    public const string NoLabelKey = "";

    public static DashboardStats Compute(IReadOnlyList<TaskCard> cards, IReadOnlyList<BoardList> lists, Board board, DateTimeOffset now, int weeks = 8)
    {
        var soonDays = board.Settings.DueSoonDays;
        int completed = 0, overdue = 0, soon = 0, noDue = 0, noLabel = 0;
        var perList = lists.ToDictionary(l => l.Id, _ => 0);
        var perLabel = board.Labels.ToDictionary(l => l.Id, _ => 0);
        var perPriority = new Dictionary<Priority, int>();
        var perState = new Dictionary<DueState, int>();

        foreach (var card in cards)
        {
            if (card.IsComplete) completed++;
            var state = DueDates.State(card, now, soonDays);
            perState[state] = perState.GetValueOrDefault(state) + 1;
            if (state == DueState.Overdue) overdue++;
            if (state is DueState.DueToday or DueState.DueSoon) soon++;
            if (card.DueDate is null) noDue++;
            if (perList.TryGetValue(card.ListId, out var inList)) perList[card.ListId] = inList + 1;
            var anyLabel = false;
            foreach (var labelId in card.LabelIds.Distinct())
            {
                if (!perLabel.TryGetValue(labelId, out var withLabel)) continue;
                perLabel[labelId] = withLabel + 1;
                anyLabel = true;
            }
            if (!anyLabel) noLabel++;
            perPriority[card.Priority] = perPriority.GetValueOrDefault(card.Priority) + 1;
        }

        var labelBars = board.Labels
            .Select(l => new BarItem(l.Id, l.Name.Length > 0 ? l.Name : l.Color, perLabel[l.Id], Palette.OrDefault(l.Color)))
            .ToList();
        labelBars.Add(new BarItem(NoLabelKey, "No label", noLabel, "gray"));

        Priority[] priorities = [Priority.Critical, Priority.High, Priority.Medium, Priority.Low, Priority.None];
        DueState[] states = [DueState.Overdue, DueState.DueToday, DueState.DueSoon, DueState.Upcoming, DueState.Complete, DueState.None];

        return new DashboardStats
        {
            Total = cards.Count,
            Completed = completed,
            Overdue = overdue,
            DueSoon = soon,
            NoDueDate = noDue,
            CompletionPercent = cards.Count == 0 ? 0 : (int)Math.Round(100.0 * completed / cards.Count, MidpointRounding.AwayFromZero),
            PerList = lists.Select(l => new BarItem(l.Id, l.Name, perList[l.Id], null, l.WipLimit is > 0 ? l.WipLimit : null)).ToList(),
            PerLabel = labelBars,
            PerPriority = priorities
                .Select(p => new BarItem(p.ToString(), p == Priority.None ? "No priority" : p.ToString(), perPriority.GetValueOrDefault(p)))
                .ToList(),
            PerDueState = states
                .Select(s => new BarItem(s.ToString(), DueDates.Describe(s), perState.GetValueOrDefault(s)))
                .ToList(),
            CompletedPerWeek = PerWeek(cards.Where(c => c.IsComplete && c.CompletedAt is not null).Select(c => c.CompletedAt!.Value), now, weeks),
            CreatedPerWeek = PerWeek(cards.Select(c => c.CreatedAt), now, weeks),
        };
    }

    /// <summary>
    /// Counts moments per Monday-based week for the last <paramref name="weeks"/> weeks, ending with the current
    /// week. Moments are converted to the offset of <paramref name="now"/> before taking their date; moments
    /// outside the window are ignored.
    /// </summary>
    public static IReadOnlyList<WeekCount> PerWeek(IEnumerable<DateTimeOffset> moments, DateTimeOffset now, int weeks = 8)
    {
        if (weeks <= 0) return [];
        var thisWeek = DueDates.StartOfWeek(DateOnly.FromDateTime(now.DateTime));
        var first = thisWeek.AddDays(-7 * (weeks - 1));
        var counts = new int[weeks];
        foreach (var moment in moments)
        {
            var date = DateOnly.FromDateTime(moment.ToOffset(now.Offset).DateTime);
            var index = (date.DayNumber - first.DayNumber) / 7;
            if (date < first || index >= weeks) continue;
            counts[index]++;
        }
        return counts.Select((count, i) => new WeekCount(first.AddDays(7 * i), count)).ToList();
    }
}

public enum TimelineZoom
{
    Week,
    Month,
    Quarter,
}

/// <summary>A card's bar on the timeline, in day columns from the start of the visible range.</summary>
public readonly record struct TimelineBar(int Offset, int Days, bool ClippedStart, bool ClippedEnd, bool SingleDay);

/// <summary>Date-range math for the timeline (Gantt) view.</summary>
public static class TimelineMath
{
    /// <summary>Widest range the timeline renders, in days (about three years).</summary>
    public const int MaxDays = 1100;

    /// <summary>Width of one day column in pixels for a zoom level.</summary>
    public static int DayWidth(TimelineZoom zoom) => zoom switch
    {
        TimelineZoom.Week => 48,
        TimelineZoom.Quarter => 8,
        _ => 24,
    };

    /// <summary>Days moved by Previous / Next.</summary>
    public static int ShiftDays(TimelineZoom zoom) => zoom switch
    {
        TimelineZoom.Week => 7,
        TimelineZoom.Quarter => 91,
        _ => 28,
    };

    /// <summary>Shortest range shown, in days.</summary>
    public static int MinDays(TimelineZoom zoom) => zoom switch
    {
        TimelineZoom.Week => 21,
        TimelineZoom.Quarter => 182,
        _ => 56,
    };

    private static int PadDays(TimelineZoom zoom) => zoom switch
    {
        TimelineZoom.Week => 3,
        TimelineZoom.Quarter => 14,
        _ => 7,
    };

    /// <summary>
    /// The dates a card covers: start to due. With only one of them it is a single day. A start after the due
    /// date is treated as the range between the two. Null when the card has neither.
    /// </summary>
    public static (DateOnly Start, DateOnly End)? Span(TaskCard card)
    {
        var start = card.StartDate ?? card.DueDate;
        var end = card.DueDate ?? card.StartDate;
        if (start is not { } s || end is not { } e) return null;
        return s <= e ? (s, e) : (e, s);
    }

    /// <summary>
    /// A range that fits every card's dates and today, padded, starting on a Monday and ending on a Sunday, at
    /// least <see cref="MinDays"/> long. Ranges wider than <see cref="MaxDays"/> are cut to a window that starts
    /// a little before today (or at the cards' end), so Previous / Next can reach the rest.
    /// </summary>
    public static (DateOnly Start, DateOnly End) FitRange(IEnumerable<TaskCard> cards, DateOnly today, TimelineZoom zoom)
    {
        var min = today;
        var max = today;
        foreach (var card in cards)
        {
            if (Span(card) is not { } span) continue;
            if (span.Start < min) min = span.Start;
            if (span.End > max) max = span.End;
        }
        var pad = PadDays(zoom);
        var start = DueDates.StartOfWeek(min.AddDays(-pad));
        var end = max.AddDays(pad);
        var minDays = MinDays(zoom);
        if (end.DayNumber - start.DayNumber + 1 < minDays) end = start.AddDays(minDays - 1);
        end = DueDates.StartOfWeek(end).AddDays(6);

        if (end.DayNumber - start.DayNumber + 1 > MaxDays)
        {
            var windowStart = DueDates.StartOfWeek(today.AddDays(-28));
            var latestStart = DueDates.StartOfWeek(end.AddDays(-(MaxDays - 1)));
            if (windowStart > latestStart) windowStart = latestStart;
            if (windowStart < start) windowStart = start;
            start = windowStart;
            end = DueDates.StartOfWeek(start.AddDays(MaxDays - 7)).AddDays(6);
        }
        return (start, end);
    }

    /// <summary>The bar for a card within <paramref name="start"/>..<paramref name="end"/>, or null if it has no dates or lies outside.</summary>
    public static TimelineBar? Bar(TaskCard card, DateOnly start, DateOnly end)
    {
        if (Span(card) is not { } span) return null;
        if (span.End < start || span.Start > end) return null;
        var from = span.Start < start ? start : span.Start;
        var to = span.End > end ? end : span.End;
        return new TimelineBar(
            from.DayNumber - start.DayNumber,
            to.DayNumber - from.DayNumber + 1,
            span.Start < start,
            span.End > end,
            span.Start == span.End);
    }

    /// <summary>Consecutive month segments covering the range: (first day in range, days in range, "Mar 2026").</summary>
    public static IReadOnlyList<(DateOnly Start, int Days, string Label)> Months(DateOnly start, DateOnly end)
    {
        var result = new List<(DateOnly, int, string)>();
        var cursor = start;
        while (cursor <= end)
        {
            var next = new DateOnly(cursor.Year, cursor.Month, 1).AddMonths(1);
            var segmentEnd = next.AddDays(-1) < end ? next.AddDays(-1) : end;
            result.Add((cursor, segmentEnd.DayNumber - cursor.DayNumber + 1, cursor.ToString("MMM yyyy", CultureInfo.InvariantCulture)));
            cursor = next;
        }
        return result;
    }

    /// <summary>Week segments (Monday-based) covering the range: (first day in range, days in range).</summary>
    public static IReadOnlyList<(DateOnly Start, int Days)> Weeks(DateOnly start, DateOnly end)
    {
        var result = new List<(DateOnly, int)>();
        var cursor = start;
        while (cursor <= end)
        {
            var next = DueDates.StartOfWeek(cursor).AddDays(7);
            var segmentEnd = next.AddDays(-1) < end ? next.AddDays(-1) : end;
            result.Add((cursor, segmentEnd.DayNumber - cursor.DayNumber + 1));
            cursor = next;
        }
        return result;
    }
}
