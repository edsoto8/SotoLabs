using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

public enum DueFilter
{
    Overdue,
    DueToday,
    DueThisWeek,
    DueNextWeek,
    DueSoon,
    NoDueDate,
    HasDueDate,
}

public enum CompletionFilter
{
    Any,
    Incomplete,
    Complete,
}

public sealed record FieldFilter(string FieldId, string Value);

/// <summary>
/// A board filter. Filters only decide visibility: they never change cards or their order. Within a
/// group (labels, priorities, due, lists) any selected value matches; different groups combine with AND.
/// </summary>
public sealed class CardFilter
{
    public string Keyword { get; set; } = "";
    public HashSet<string> LabelIds { get; set; } = [];
    /// <summary>When true a card must have every selected label instead of any.</summary>
    public bool MatchAllLabels { get; set; }
    public bool NoLabels { get; set; }
    public HashSet<Priority> Priorities { get; set; } = [];
    public HashSet<DueFilter> Due { get; set; } = [];
    public CompletionFilter Completion { get; set; }
    public HashSet<string> ListIds { get; set; } = [];
    /// <summary>Only cards created within this many days.</summary>
    public int? CreatedWithinDays { get; set; }
    /// <summary>Only cards updated within this many days.</summary>
    public int? UpdatedWithinDays { get; set; }
    public bool HasAttachments { get; set; }
    public bool IncompleteChecklist { get; set; }
    public bool OpenSubtasks { get; set; }
    public List<FieldFilter> Fields { get; set; } = [];

    public bool IsActive => ActiveCount > 0;

    public int ActiveCount =>
        (Keyword.Trim().Length > 0 ? 1 : 0) + LabelIds.Count + (NoLabels ? 1 : 0) + Priorities.Count + Due.Count +
        (Completion != CompletionFilter.Any ? 1 : 0) + ListIds.Count + (CreatedWithinDays is not null ? 1 : 0) +
        (UpdatedWithinDays is not null ? 1 : 0) + (HasAttachments ? 1 : 0) + (IncompleteChecklist ? 1 : 0) + (OpenSubtasks ? 1 : 0) + Fields.Count;

    public void Clear()
    {
        Keyword = "";
        LabelIds.Clear();
        MatchAllLabels = false;
        NoLabels = false;
        Priorities.Clear();
        Due.Clear();
        Completion = CompletionFilter.Any;
        ListIds.Clear();
        CreatedWithinDays = null;
        UpdatedWithinDays = null;
        HasAttachments = false;
        IncompleteChecklist = false;
        OpenSubtasks = false;
        Fields.Clear();
    }

    public bool Matches(TaskCard card, Board board, DateTimeOffset now)
    {
        if (ListIds.Count > 0 && !ListIds.Contains(card.ListId)) return false;

        if (LabelIds.Count > 0 || NoLabels)
        {
            var labelMatch = NoLabels && card.LabelIds.Count == 0;
            if (LabelIds.Count > 0)
            {
                labelMatch |= MatchAllLabels
                    ? LabelIds.All(card.LabelIds.Contains)
                    : card.LabelIds.Any(LabelIds.Contains);
            }
            if (!labelMatch) return false;
        }

        if (Priorities.Count > 0 && !Priorities.Contains(card.Priority)) return false;

        if (Completion == CompletionFilter.Complete && !card.IsComplete) return false;
        if (Completion == CompletionFilter.Incomplete && card.IsComplete) return false;

        if (Due.Count > 0 && !Due.Any(d => MatchesDue(d, card, now, board.Settings.DueSoonDays))) return false;

        if (CreatedWithinDays is { } created && card.CreatedAt < now.AddDays(-created)) return false;
        if (UpdatedWithinDays is { } updated && card.UpdatedAt < now.AddDays(-updated)) return false;
        if (HasAttachments && card.Attachments.Count == 0) return false;
        if (IncompleteChecklist && !card.HasIncompleteChecklist) return false;
        if (OpenSubtasks && !card.HasOpenSubtasks) return false;

        foreach (var field in Fields)
        {
            var definition = board.FindField(field.FieldId);
            if (definition is null) continue;
            card.CustomFieldValues.TryGetValue(field.FieldId, out var value);
            if (!FieldMatches(definition, value, field.Value)) return false;
        }

        var keyword = Keyword.Trim();
        if (keyword.Length > 0 && !SearchService.CardMatches(card, board, SearchService.Terms(keyword))) return false;

        return true;
    }

    public static bool MatchesDue(DueFilter filter, TaskCard card, DateTimeOffset now, int soonDays = 2)
    {
        var today = DateOnly.FromDateTime(now.DateTime);
        var weekStart = DueDates.StartOfWeek(today);
        return filter switch
        {
            DueFilter.Overdue => DueDates.State(card, now, soonDays) == DueState.Overdue,
            DueFilter.DueToday => card.DueDate == today,
            DueFilter.DueThisWeek => card.DueDate is { } d && d >= weekStart && d < weekStart.AddDays(7),
            DueFilter.DueNextWeek => card.DueDate is { } n && n >= weekStart.AddDays(7) && n < weekStart.AddDays(14),
            DueFilter.DueSoon => DueDates.State(card, now, soonDays) is DueState.DueSoon or DueState.DueToday,
            DueFilter.NoDueDate => card.DueDate is null,
            DueFilter.HasDueDate => card.DueDate is not null,
            _ => true,
        };
    }

    /// <summary>
    /// Checkbox/dropdown: equality ("" matches empty). Text/URL: contains. Number: "&gt;=5", "&lt;3", "=2" or a
    /// plain value. Date: "&gt;=2026-01-01" style comparisons or equality.
    /// </summary>
    public static bool FieldMatches(CustomFieldDefinition field, string? value, string filter)
    {
        value ??= "";
        switch (field.Type)
        {
            case CustomFieldType.Checkbox:
                return (value == "true") == (filter == "true");
            case CustomFieldType.Dropdown:
                return string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);
            case CustomFieldType.Number:
                {
                    var (op, operand) = SplitOperator(filter);
                    if (!double.TryParse(operand, NumberStyles.Float, CultureInfo.InvariantCulture, out var target)) return true;
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return false;
                    return Compare(number.CompareTo(target), op);
                }
            case CustomFieldType.Date:
                {
                    var (op, operand) = SplitOperator(filter);
                    if (!DateOnly.TryParse(operand, CultureInfo.InvariantCulture, out var target)) return true;
                    if (!DateOnly.TryParse(value, CultureInfo.InvariantCulture, out var date)) return false;
                    return Compare(date.CompareTo(target), op);
                }
            default:
                return filter.Length == 0 ? value.Length == 0 : value.Contains(filter, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static (string Op, string Operand) SplitOperator(string filter)
    {
        filter = filter.Trim();
        foreach (var op in new[] { ">=", "<=", ">", "<", "=" })
        {
            if (filter.StartsWith(op, StringComparison.Ordinal)) return (op, filter[op.Length..].Trim());
        }
        return ("=", filter);
    }

    private static bool Compare(int comparison, string op) => op switch
    {
        ">=" => comparison >= 0,
        "<=" => comparison <= 0,
        ">" => comparison > 0,
        "<" => comparison < 0,
        _ => comparison == 0,
    };

    /// <summary>Cards of a board that pass the filter, in board order.</summary>
    public IReadOnlyList<TaskCard> Apply(ProjectStore store, Board board) =>
        store.VisibleCardsOf(board.Id).Where(c => Matches(c, board, store.Clock.Now)).ToList();
}
