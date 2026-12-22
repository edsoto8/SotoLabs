using System.Security.Cryptography;
using System.Text;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>
/// Generates copies of recurring cards. It runs when the app opens and periodically while it is open;
/// nothing runs while the app is closed. When occurrences were missed, only the most recent one is
/// generated (no flood of catch-up cards). Each occurrence has a deterministic card id derived from the
/// source card and the date, so it can never be generated twice — not even by two open tabs.
/// </summary>
public static class RecurrenceService
{
    /// <summary>The next occurrence strictly after <paramref name="from"/>.</summary>
    public static DateOnly Next(RecurrenceRule rule, DateOnly from)
    {
        var interval = Math.Max(1, rule.Interval);
        switch (rule.Frequency)
        {
            case RecurrenceFrequency.Daily:
            case RecurrenceFrequency.EveryNDays:
                return from.AddDays(interval);
            case RecurrenceFrequency.Weekly:
                return from.AddDays(7 * interval);
            case RecurrenceFrequency.Monthly:
            {
                var month = from.AddMonths(interval);
                var day = Math.Clamp(rule.DayOfMonth ?? from.Day, 1, 31);
                return new DateOnly(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
            }
            case RecurrenceFrequency.DaysOfWeek:
                if (rule.DaysOfWeek.Count == 0) return from.AddDays(7);
                for (var d = 1; d <= 7; d++)
                {
                    var candidate = from.AddDays(d);
                    if (rule.DaysOfWeek.Contains(candidate.DayOfWeek)) return candidate;
                }
                return from.AddDays(7);
            default:
                return from.AddDays(interval);
        }
    }

    /// <summary>The first occurrence on or after <paramref name="date"/>.</summary>
    public static DateOnly FirstOnOrAfter(RecurrenceRule rule, DateOnly date) =>
        rule.Frequency == RecurrenceFrequency.DaysOfWeek && rule.DaysOfWeek.Count > 0 && !rule.DaysOfWeek.Contains(date.DayOfWeek)
            ? Next(rule, date)
            : date;

    public static string Describe(RecurrenceRule rule)
    {
        var n = Math.Max(1, rule.Interval);
        return rule.Frequency switch
        {
            RecurrenceFrequency.Daily => n == 1 ? "Every day" : $"Every {n} days",
            RecurrenceFrequency.EveryNDays => $"Every {n} days",
            RecurrenceFrequency.Weekly => n == 1 ? "Every week" : $"Every {n} weeks",
            RecurrenceFrequency.Monthly => n == 1 ? "Every month" : $"Every {n} months",
            RecurrenceFrequency.DaysOfWeek => "Every " + string.Join(", ", rule.DaysOfWeek.OrderBy(d => ((int)d + 6) % 7).Select(d => d.ToString()[..3])),
            _ => rule.Frequency.ToString(),
        };
    }

    /// <summary>Deterministic id for the copy of <paramref name="sourceId"/> due on <paramref name="date"/>.</summary>
    public static string OccurrenceId(string sourceId, DateOnly date)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{sourceId}|{date:yyyy-MM-dd}"));
        return "r-" + Convert.ToBase64String(bytes, 0, 15).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Generates every due occurrence. Not undoable. Returns the cards created.</summary>
    public static IReadOnlyList<TaskCard> Run(ProjectStore store)
    {
        var today = DateOnly.FromDateTime(store.Clock.Now.DateTime);
        var due = store.Cards.Values
            .Where(c => c.Recurrence is { Enabled: true } r && r.NextOccurrence <= today && !c.IsArchived
                        && store.FindBoard(c.BoardId) is { IsArchived: false })
            .ToList();
        if (due.Count == 0) return [];

        return store.Mutate("Recurring cards", scope =>
        {
            var created = new List<TaskCard>();
            foreach (var source in due)
            {
                var rule = source.Recurrence!;
                scope.Touch(source);
                if (rule.NextOccurrence < today.AddYears(-1))
                {
                    // A date this old (for example from an imported file) is not a real backlog: start again from
                    // tomorrow instead of creating a copy for some date long ago.
                    rule.NextOccurrence = FirstOnOrAfter(rule, today.AddDays(1));
                    continue;
                }
                // Advance past every missed occurrence, remembering the latest one that is due.
                var occurrence = rule.NextOccurrence;
                var next = Next(rule, occurrence);
                var guard = 0;
                while (next <= today && guard++ < 10_000)
                {
                    occurrence = next;
                    next = Next(rule, occurrence);
                }
                rule.NextOccurrence = next;

                var id = OccurrenceId(source.Id, occurrence);
                if (store.FindCard(id) is not null) continue;
                if (store.CardsOf(source.BoardId).Any(c => c.RecurrenceSourceId == source.Id && c.OccurrenceDate == occurrence)) continue;

                var list = store.FindList(rule.TargetListId) is { IsArchived: false } target && target.BoardId == source.BoardId
                    ? target
                    : store.FindList(source.ListId) is { IsArchived: false } own ? own : store.ActiveListsOf(source.BoardId).FirstOrDefault();
                if (list is null) continue;

                var copy = CardOps.Copy(scope, source, list, store.ActiveCardsIn(list.Id).Count, id: id);
                copy.RecurrenceSourceId = source.Id;
                copy.OccurrenceDate = occurrence;
                copy.DueDate = occurrence;
                copy.DueTime = source.DueTime;
                copy.StartDate = null;
                copy.IsComplete = false;
                copy.CompletedAt = null;
                foreach (var item in copy.Checklists.SelectMany(c => c.Items))
                {
                    item.IsComplete = false;
                    item.CompletedAt = null;
                }
                foreach (var subtask in copy.Subtasks)
                {
                    subtask.Status = SubtaskStatus.ToDo;
                    subtask.CompletedAt = null;
                }
                scope.Log(copy.BoardId, copy.Id, ActivityAction.RecurringCardCreated, copy.Title, null, occurrence.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
                created.Add(copy);
            }
            return created;
        }, undoable: false);
    }
}
