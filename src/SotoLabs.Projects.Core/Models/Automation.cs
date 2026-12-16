namespace SotoLabs.Projects.Core.Models;

public enum RuleTrigger
{
    /// <summary>A card is moved into <see cref="AutomationRule.TriggerListId"/>.</summary>
    CardEntersList,
    /// <summary>A card is moved out of <see cref="AutomationRule.TriggerListId"/>.</summary>
    CardLeavesList,
    /// <summary>A card is marked complete.</summary>
    CardCompleted,
    /// <summary>The last open checklist item of a card is completed.</summary>
    ChecklistCompleted,
    /// <summary>A card's due date/time passes while it is incomplete. Evaluated when the app opens and while it runs.</summary>
    CardOverdue,
}

public enum RuleAction
{
    MarkComplete,
    MarkIncomplete,
    AddLabel,
    RemoveLabel,
    /// <summary>Sets the due date to today + <see cref="AutomationRule.Days"/>.</summary>
    SetDueInDays,
    MoveToList,
}

/// <summary>A deterministic "when X then Y" board rule.</summary>
public sealed class AutomationRule
{
    public string Id { get; set; } = Ids.New();
    public bool Enabled { get; set; } = true;
    public RuleTrigger Trigger { get; set; }
    public string? TriggerListId { get; set; }
    public RuleAction Action { get; set; }
    public string? ActionLabelId { get; set; }
    public string? ActionListId { get; set; }
    public int Days { get; set; } = 1;
}

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    /// <summary>On the selected days of the week, every week.</summary>
    DaysOfWeek,
    /// <summary>Every <see cref="RecurrenceRule.Interval"/> days.</summary>
    EveryNDays,
}

/// <summary>
/// Makes a card a recurring "template": a copy is created for each occurrence. Generated copies carry
/// <see cref="TaskCard.RecurrenceSourceId"/> and <see cref="TaskCard.OccurrenceDate"/>, which is how
/// duplicates are detected.
/// </summary>
public sealed class RecurrenceRule
{
    public bool Enabled { get; set; } = true;
    public RecurrenceFrequency Frequency { get; set; }
    /// <summary>Repeat every N units (days, weeks or months). At least 1.</summary>
    public int Interval { get; set; } = 1;
    public List<DayOfWeek> DaysOfWeek { get; set; } = [];
    /// <summary>The next occurrence that has not been generated yet.</summary>
    public DateOnly NextOccurrence { get; set; }
    /// <summary>
    /// For monthly rules: the day of the month to repeat on (1–31; shorter months use their last day), so a rule
    /// for the 31st does not drift to the 28th after February. Null means the day of the previous occurrence.
    /// </summary>
    public int? DayOfMonth { get; set; }
    /// <summary>List that new copies go into. Null means the source card's current list.</summary>
    public string? TargetListId { get; set; }
}
