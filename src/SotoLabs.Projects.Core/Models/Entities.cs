using System.Text.Json.Serialization;
namespace SotoLabs.Projects.Core.Models;

/// <summary>The kinds of top-level records the store keeps and persists. Each maps to one IndexedDB object store.</summary>
public enum EntityKind
{
    Workspace,
    Board,
    List,
    Card,
    Template,
}

/// <summary>A persisted top-level record. Ids are opaque strings so imported ids and future server ids fit.</summary>
public interface IEntity
{
    string Id { get; }
    DateTimeOffset CreatedAt { get; set; }
    DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Records that can be archived (non-destructive delete).</summary>
public interface IArchivable
{
    bool IsArchived { get; set; }
    DateTimeOffset? ArchivedAt { get; set; }
}

public sealed class Workspace : IEntity, IArchivable
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>A short emoji or one or two characters shown as the workspace avatar.</summary>
    public string Icon { get; set; } = "";
    public string Color { get; set; } = "blue";
    public double Position { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Board : IEntity, IArchivable
{
    public string Id { get; set; } = Ids.New();
    public string WorkspaceId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string BackgroundColor { get; set; } = "blue";
    /// <summary>Id of a locally stored image (IndexedDB files store), or null.</summary>
    public string? BackgroundImageFileId { get; set; }
    public bool IsFavorite { get; set; }
    public double Position { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }

    public int NextCardNumber { get; set; } = 1;
    public List<Label> Labels { get; set; } = [];
    public List<CustomFieldDefinition> CustomFields { get; set; } = [];
    public List<AutomationRule> Rules { get; set; } = [];
    public BoardSettings Settings { get; set; } = new();
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Label? FindLabel(string id) => Labels.Find(l => l.Id == id);
    public CustomFieldDefinition? FindField(string id) => CustomFields.Find(f => f.Id == id);
}

public sealed class BoardSettings
{
    public BoardView DefaultView { get; set; } = BoardView.Kanban;
    /// <summary>Show custom fields flagged "show on card", checklist badges and so on.</summary>
    public bool ShowCardBadges { get; set; } = true;
    /// <summary>Number of days ahead that counts as "due soon".</summary>
    public int DueSoonDays { get; set; } = 2;
}

public enum BoardView
{
    Kanban,
    Table,
    Calendar,
    Dashboard,
    Timeline,
}

public sealed class BoardList : IEntity, IArchivable
{
    public string Id { get; set; } = Ids.New();
    public string BoardId { get; set; } = "";
    public string Name { get; set; } = "";
    public double Position { get; set; }
    public bool IsCollapsed { get; set; }
    /// <summary>Optional work-in-progress limit. Null or 0 means no limit.</summary>
    public int? WipLimit { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum Priority
{
    None = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}

public sealed class TaskCard : IEntity, IArchivable
{
    public string Id { get; set; } = Ids.New();
    public string BoardId { get; set; } = "";
    public string ListId { get; set; } = "";
    /// <summary>Short, board-scoped number shown as #12.</summary>
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> LabelIds { get; set; } = [];
    public Priority Priority { get; set; }
    /// <summary>Start date, a calendar date in the user's local time zone.</summary>
    public DateOnly? StartDate { get; set; }
    /// <summary>Due date, a calendar date in the user's local time zone.</summary>
    public DateOnly? DueDate { get; set; }
    /// <summary>Optional wall-clock due time on <see cref="DueDate"/>. Null means "end of day".</summary>
    public TimeOnly? DueTime { get; set; }
    public bool IsComplete { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>Pieces of work inside the card (the card is the ticket, subtasks are what it takes to finish it).</summary>
    public List<Subtask> Subtasks { get; set; } = [];
    public List<Checklist> Checklists { get; set; } = [];
    public List<Attachment> Attachments { get; set; } = [];
    public List<Comment> Comments { get; set; } = [];
    /// <summary>Custom field values keyed by field id. Values are invariant-culture strings.</summary>
    public Dictionary<string, string> CustomFieldValues { get; set; } = [];
    public string? CoverColor { get; set; }
    public double Position { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public RecurrenceRule? Recurrence { get; set; }
    /// <summary>For a card generated by a recurring card: the id of that card.</summary>
    public string? RecurrenceSourceId { get; set; }
    /// <summary>For a generated card: the occurrence date it was generated for.</summary>
    public DateOnly? OccurrenceDate { get; set; }
    /// <summary>Rule ids that have already applied a one-shot (time-based) action to this card.</summary>
    public List<string> AutomationMarks { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public (int Done, int Total) ChecklistProgress()
    {
        int done = 0, total = 0;
        foreach (var checklist in Checklists)
        {
            total += checklist.Items.Count;
            foreach (var item in checklist.Items)
            {
                if (item.IsComplete) done++;
            }
        }
        return (done, total);
    }

    public (int Done, int Total) SubtaskProgress() =>
        (Subtasks.Count(s => s.Status == SubtaskStatus.Done), Subtasks.Count);

    [JsonIgnore]
    public bool HasOpenSubtasks => Subtasks.Exists(s => s.Status != SubtaskStatus.Done);

    [JsonIgnore]
    public bool HasIncompleteChecklist
    {
        get
        {
            var (done, total) = ChecklistProgress();
            return total > 0 && done < total;
        }
    }
}

public enum SubtaskStatus
{
    ToDo,
    InProgress,
    Done,
}

/// <summary>
/// A unit of work inside a card. Unlike a checklist item it has a status (to do, in progress, done) and its own
/// notes, so a card can be a ticket and its subtasks the work that has to happen for it.
/// </summary>
public sealed class Subtask
{
    public string Id { get; set; } = Ids.New();
    public string Title { get; set; } = "";
    public SubtaskStatus Status { get; set; }
    /// <summary>Optional details, rendered as lightweight Markdown.</summary>
    public string Notes { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    [JsonIgnore]
    public bool IsDone => Status == SubtaskStatus.Done;
}

public sealed class Checklist
{
    public string Id { get; set; } = Ids.New();
    public string Title { get; set; } = "Checklist";
    public bool HideCompleted { get; set; }
    public List<ChecklistItem> Items { get; set; } = [];

    [JsonIgnore]
    public int Done => Items.Count(i => i.IsComplete);

    /// <summary>Whole-number completion percentage, 0 when there are no items.</summary>
    [JsonIgnore]
    public int Percent => Items.Count == 0 ? 0 : (int)Math.Round(100.0 * Done / Items.Count);
}

public sealed class ChecklistItem
{
    public string Id { get; set; } = Ids.New();
    public string Text { get; set; } = "";
    public bool IsComplete { get; set; }
    public DateOnly? DueDate { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class Label
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    /// <summary>A palette key (see <see cref="Palette"/>).</summary>
    public string Color { get; set; } = "blue";
}

public enum AttachmentKind
{
    File,
    Link,
}

public sealed class Attachment
{
    public string Id { get; set; } = Ids.New();
    public AttachmentKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>For links: the http(s) URL.</summary>
    public string? Url { get; set; }
    /// <summary>For files: the key of the blob in the IndexedDB files store.</summary>
    public string? FileId { get; set; }
    public long Size { get; set; }
    public string ContentType { get; set; } = "";
    public DateTimeOffset AddedAt { get; set; }
}

public sealed class Comment
{
    public string Id { get; set; } = Ids.New();
    public string Text { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EditedAt { get; set; }
}

public enum CustomFieldType
{
    Text,
    Number,
    Date,
    Checkbox,
    Dropdown,
    Url,
}

public sealed class CustomFieldDefinition
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public CustomFieldType Type { get; set; }
    public List<string> Options { get; set; } = [];
    public bool ShowOnCard { get; set; }
}

/// <summary>One recorded change. Activity is append-only and is not rolled back by undo.</summary>
public sealed class ActivityEntry
{
    public string Id { get; set; } = Ids.New();
    public string BoardId { get; set; } = "";
    public string? CardId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public ActivityAction Action { get; set; }
    /// <summary>A human-readable name of what changed, e.g. the card title or the checklist item.</summary>
    public string Entity { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

public enum ActivityAction
{
    CardCreated,
    CardMoved,
    TitleChanged,
    DescriptionChanged,
    PriorityChanged,
    LabelAdded,
    LabelRemoved,
    DatesChanged,
    ChecklistItemCompleted,
    ChecklistItemReopened,
    CardCompleted,
    CardReopened,
    CardArchived,
    CardRestored,
    CommentAdded,
    AttachmentAdded,
    AttachmentRemoved,
    ListCreated,
    ListArchived,
    ListRestored,
    BoardCreated,
    AutomationApplied,
    RecurringCardCreated,
    CustomFieldChanged,
    SubtaskAdded,
    SubtaskStatusChanged,
    SubtaskRemoved,
}
