using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Card, checklist, comment and attachment operations. Each public method is one undoable step.</summary>
public sealed class CardService(ProjectStore store)
{
    public TaskCard Create(string listId, string title, int? index = null)
    {
        var list = store.FindList(listId) ?? throw new ArgumentException("Unknown list.", nameof(listId));
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A card needs a title.", nameof(title));
        return store.Mutate("Add card", scope => CardOps.Create(scope, list, title, index));
    }

    public void Edit(TaskCard card, Action<TaskCard> edit, string label = "Edit card") =>
        store.Mutate(label, scope => CardOps.Edit(scope, card, edit));

    public void Rename(TaskCard card, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Trim() == card.Title) return;
        Edit(card, c => c.Title = title, "Rename card");
    }

    public void SetDescription(TaskCard card, string description)
    {
        if (description == card.Description) return;
        Edit(card, c => c.Description = description, "Edit description");
    }

    public void SetPriority(TaskCard card, Priority priority) => Edit(card, c => c.Priority = priority, "Change priority");

    public void SetDates(TaskCard card, DateOnly? start, DateOnly? due, TimeOnly? dueTime) =>
        Edit(card, c =>
        {
            c.StartDate = start;
            c.DueDate = due;
            c.DueTime = due is null ? null : dueTime;
        }, "Change dates");

    public void SetCover(TaskCard card, string? color) =>
        Edit(card, c => c.CoverColor = color is null ? null : Palette.OrDefault(color), "Change cover");

    public void ToggleLabel(TaskCard card, string labelId) =>
        Edit(card, c =>
        {
            if (!c.LabelIds.Remove(labelId)) c.LabelIds.Add(labelId);
        }, "Change labels");

    public void SetCustomField(TaskCard card, string fieldId, string? value) =>
        Edit(card, c =>
        {
            if (string.IsNullOrEmpty(value)) c.CustomFieldValues.Remove(fieldId);
            else c.CustomFieldValues[fieldId] = value;
        }, "Change field");

    public void SetComplete(TaskCard card, bool complete) =>
        store.Mutate(complete ? "Complete card" : "Reopen card", scope => CardOps.SetComplete(scope, card, complete));

    public void Move(TaskCard card, string listId, int index)
    {
        var list = store.FindList(listId) ?? throw new ArgumentException("Unknown list.", nameof(listId));
        store.Mutate("Move card", scope => CardOps.Move(scope, card, list, index));
    }

    /// <summary>Index of a card among the active cards of its list.</summary>
    public int IndexOf(TaskCard card)
    {
        var cards = store.ActiveCardsIn(card.ListId);
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i].Id == card.Id) return i;
        }
        return -1;
    }

    public TaskCard Duplicate(TaskCard card)
    {
        var list = store.FindList(card.ListId)!;
        return store.Mutate("Duplicate card", scope => CardOps.Copy(scope, card, list, IndexOf(card) + 1, card.Title + " (copy)"));
    }

    public TaskCard CopyTo(TaskCard card, string listId, int index, string? title = null)
    {
        var list = store.FindList(listId) ?? throw new ArgumentException("Unknown list.", nameof(listId));
        title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        return store.Mutate("Copy card", scope => CardOps.Copy(scope, card, list, index, title));
    }

    public void Archive(TaskCard card) => store.Mutate("Archive card", scope => CardOps.Archive(scope, card, true));

    public void Restore(TaskCard card) => store.Mutate("Restore card", scope => CardOps.Archive(scope, card, false));

    public void Delete(TaskCard card) => store.Mutate("Delete card", scope => scope.Remove(card));

    // ------------------------------------------------------------ subtasks

    /// <summary>Adds one subtask at the end. Returns null for a blank title.</summary>
    public Subtask? AddSubtask(TaskCard card, string title) => AddSubtasks(card, [title]).FirstOrDefault();

    /// <summary>
    /// Adds several subtasks in one undo step. Each entry may carry a list marker (<c>- </c>, <c>1. </c>,
    /// <c>[ ] </c>, <c>[x] </c>); a checked box adds the subtask as done. Blank entries are skipped.
    /// </summary>
    public IReadOnlyList<Subtask> AddSubtasks(TaskCard card, IEnumerable<string> titles)
    {
        var parsed = titles.Select(ParseSubtaskLine).Where(p => p.Title.Length > 0).ToList();
        if (parsed.Count == 0) return [];
        return store.Mutate(parsed.Count == 1 ? "Add subtask" : "Add subtasks", scope => AddParsedSubtasks(scope, card, parsed));
    }

    public void EditSubtask(TaskCard card, string subtaskId, string title, string notes, DateOnly? due) =>
        SubtaskEdit(card, subtaskId, "Edit subtask", (_, s) =>
        {
            if (!string.IsNullOrWhiteSpace(title)) s.Title = title.ReplaceLineEndings(" ").Trim();
            s.Notes = notes.TrimEnd();
            s.DueDate = due;
        });

    public void SetSubtaskStatus(TaskCard card, string subtaskId, SubtaskStatus status) =>
        SubtaskEdit(card, subtaskId, "Change subtask status", (scope, s) =>
        {
            if (s.Status == status || !Enum.IsDefined(status)) return;
            var old = s.Status;
            s.Status = status;
            s.CompletedAt = status == SubtaskStatus.Done ? scope.Now : null;
            scope.Log(card.BoardId, card.Id, ActivityAction.SubtaskStatusChanged, s.Title, SubtaskStatusText(old), SubtaskStatusText(status));
        });

    /// <summary>Done becomes to do; anything else becomes done.</summary>
    public void ToggleSubtask(TaskCard card, string subtaskId)
    {
        var subtask = card.Subtasks.Find(s => s.Id == subtaskId);
        if (subtask is null) return;
        SetSubtaskStatus(card, subtaskId, subtask.IsDone ? SubtaskStatus.ToDo : SubtaskStatus.Done);
    }

    public void DeleteSubtask(TaskCard card, string subtaskId) =>
        SubtaskEdit(card, subtaskId, "Delete subtask", (scope, s) =>
        {
            card.Subtasks.Remove(s);
            scope.Log(card.BoardId, card.Id, ActivityAction.SubtaskRemoved, card.Title, s.Title, null);
        });

    /// <summary>Moves a subtask to its final <paramref name="index"/>, counted without the subtask itself.</summary>
    public void MoveSubtask(TaskCard card, string subtaskId, int index) =>
        SubtaskEdit(card, subtaskId, "Reorder subtask", (_, s) =>
        {
            card.Subtasks.Remove(s);
            card.Subtasks.Insert(Math.Clamp(index, 0, card.Subtasks.Count), s);
        });

    /// <summary>Turns a subtask into a new card placed right after this card; the subtask is removed.</summary>
    public TaskCard ConvertSubtaskToCard(TaskCard card, string subtaskId) =>
        store.Mutate("Convert subtask to card", scope =>
        {
            var subtask = card.Subtasks.First(s => s.Id == subtaskId);
            var list = store.FindList(card.ListId)!;
            var index = IndexOf(card) + 1;
            scope.Touch(card);
            card.Subtasks.Remove(subtask);
            var created = CardOps.Create(scope, list, subtask.Title, index);
            created.DueDate = subtask.DueDate;
            var origin = $"Created from a subtask of #{card.Number} {card.Title}.";
            created.Description = subtask.Notes.Length > 0 ? subtask.Notes + "\n\n" + origin : origin;
            if (subtask.IsDone) CardOps.SetComplete(scope, created, true);
            return created;
        });

    /// <summary>
    /// Turns each non-empty line of a comment into a subtask and removes the comment, in one undo step.
    /// Returns the subtasks created (none, and the comment is kept, when it has no usable lines).
    /// </summary>
    public IReadOnlyList<Subtask> ConvertCommentToSubtasks(TaskCard card, string commentId)
    {
        var comment = card.Comments.Find(c => c.Id == commentId);
        if (comment is null) return [];
        var parsed = comment.Text.Split('\n').Select(ParseSubtaskLine).Where(p => p.Title.Length > 0).ToList();
        if (parsed.Count == 0) return [];
        return store.Mutate("Convert comment to subtasks", scope =>
        {
            // Touch before changing anything so undo restores the comment too.
            scope.Touch(card);
            card.Comments.Remove(comment);
            return AddParsedSubtasks(scope, card, parsed);
        });
    }

    public static string SubtaskStatusText(SubtaskStatus status) => status switch
    {
        SubtaskStatus.InProgress => "In progress",
        SubtaskStatus.Done => "Done",
        _ => "To do",
    };

    /// <summary>Strips a leading list marker or task box (Markdown style) from one line.</summary>
    internal static (string Title, bool Done) ParseSubtaskLine(string line)
    {
        var text = (line ?? "").Trim();
        var done = false;
        if (text is "-" or "*" or "+" or "•") return ("", false);
        // "- ", "* ", "+ ", "1. ", "1) "
        if (text.Length > 1 && text[0] is '-' or '*' or '+' or '•' && char.IsWhiteSpace(text[1])) text = text[2..].TrimStart();
        else
        {
            var digits = 0;
            while (digits < text.Length && char.IsAsciiDigit(text[digits])) digits++;
            if (digits > 0 && digits + 1 < text.Length && text[digits] is '.' or ')' && char.IsWhiteSpace(text[digits + 1])) text = text[(digits + 2)..].TrimStart();
        }
        // "[ ] ", "[x] "
        if (text.Length >= 3 && text[0] == '[' && text[2] == ']' && text[1] is ' ' or 'x' or 'X' && (text.Length == 3 || char.IsWhiteSpace(text[3])))
        {
            done = text[1] != ' ';
            text = text[3..].TrimStart();
        }
        return (text.Trim(), done);
    }

    private static List<Subtask> AddParsedSubtasks(ChangeScope scope, TaskCard card, List<(string Title, bool Done)> parsed)
    {
        scope.Touch(card);
        var added = new List<Subtask>();
        foreach (var (title, done) in parsed)
        {
            var subtask = new Subtask
            {
                Title = title.Length <= 500 ? title : title[..500],
                CreatedAt = scope.Now,
                Status = done ? SubtaskStatus.Done : SubtaskStatus.ToDo,
                CompletedAt = done ? scope.Now : null,
            };
            card.Subtasks.Add(subtask);
            added.Add(subtask);
            scope.Log(card.BoardId, card.Id, ActivityAction.SubtaskAdded, card.Title, null, subtask.Title);
        }
        return added;
    }

    private void SubtaskEdit(TaskCard card, string subtaskId, string label, Action<ChangeScope, Subtask> edit) =>
        store.Mutate(label, scope =>
        {
            var subtask = card.Subtasks.Find(s => s.Id == subtaskId);
            if (subtask is null) return;
            scope.Touch(card);
            edit(scope, subtask);
        });

    // ------------------------------------------------------------ checklists

    public Checklist AddChecklist(TaskCard card, string title, Checklist? copyFrom = null) =>
        store.Mutate("Add checklist", scope =>
        {
            scope.Touch(card);
            var checklist = new Checklist { Title = string.IsNullOrWhiteSpace(title) ? "Checklist" : title.Trim() };
            if (copyFrom is not null)
            {
                checklist.Items = copyFrom.Items
                    .Select(i => new ChecklistItem { Text = i.Text, DueDate = i.DueDate })
                    .ToList();
            }
            card.Checklists.Add(checklist);
            return checklist;
        });

    public Checklist DuplicateChecklist(TaskCard card, Checklist checklist) =>
        AddChecklist(card, checklist.Title + " (copy)", checklist);

    public void RenameChecklist(TaskCard card, string checklistId, string title) =>
        ChecklistEdit(card, "Rename checklist", (_, c) => { if (!string.IsNullOrWhiteSpace(title)) c.Title = title.Trim(); }, checklistId);

    public void DeleteChecklist(TaskCard card, string checklistId) =>
        store.Mutate("Delete checklist", scope =>
        {
            scope.Touch(card);
            card.Checklists.RemoveAll(c => c.Id == checklistId);
        });

    public void ToggleHideCompleted(TaskCard card, string checklistId) =>
        ChecklistEdit(card, "Hide completed items", (_, c) => c.HideCompleted = !c.HideCompleted, checklistId);

    public ChecklistItem? AddItem(TaskCard card, string checklistId, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        ChecklistItem? item = null;
        ChecklistEdit(card, "Add item", (_, c) =>
        {
            item = new ChecklistItem { Text = text.Trim() };
            c.Items.Add(item);
        }, checklistId);
        return item;
    }

    public void EditItem(TaskCard card, string checklistId, string itemId, string text, DateOnly? due) =>
        ChecklistEdit(card, "Edit item", (_, c) =>
        {
            var item = c.Items.Find(i => i.Id == itemId);
            if (item is null) return;
            if (!string.IsNullOrWhiteSpace(text)) item.Text = text.Trim();
            item.DueDate = due;
        }, checklistId);

    public void ToggleItem(TaskCard card, string checklistId, string itemId) =>
        ChecklistEdit(card, "Toggle item", (scope, c) =>
        {
            var item = c.Items.Find(i => i.Id == itemId);
            if (item is null) return;
            var wasDone = CardOps.AllChecklistsDone(card);
            item.IsComplete = !item.IsComplete;
            item.CompletedAt = item.IsComplete ? scope.Now : null;
            scope.Log(card.BoardId, card.Id,
                item.IsComplete ? ActivityAction.ChecklistItemCompleted : ActivityAction.ChecklistItemReopened, item.Text, null, c.Title);
            CardOps.NoteChecklistProgress(scope, card, wasDone);
        }, checklistId);

    public void DeleteItem(TaskCard card, string checklistId, string itemId) =>
        ChecklistEdit(card, "Delete item", (_, c) => c.Items.RemoveAll(i => i.Id == itemId), checklistId);

    /// <summary>
    /// Moves an item so it ends up at <paramref name="index"/> in a checklist of the same card (may be another
    /// checklist). The index is the item's final position, counted without the item itself.
    /// </summary>
    public void MoveItem(TaskCard card, string itemId, string targetChecklistId, int index) =>
        store.Mutate("Reorder item", scope =>
        {
            scope.Touch(card);
            var source = card.Checklists.Find(c => c.Items.Any(i => i.Id == itemId));
            var target = card.Checklists.Find(c => c.Id == targetChecklistId);
            if (source is null || target is null) return;
            var item = source.Items.First(i => i.Id == itemId);
            var oldIndex = source.Items.IndexOf(item);
            source.Items.RemoveAt(oldIndex);
            target.Items.Insert(Math.Clamp(index, 0, target.Items.Count), item);
        });

    /// <summary>Turns a checklist item into a new card placed right after this card; the item is removed.</summary>
    public TaskCard ConvertItemToCard(TaskCard card, string checklistId, string itemId) =>
        store.Mutate("Convert item to card", scope =>
        {
            var checklist = card.Checklists.First(c => c.Id == checklistId);
            var item = checklist.Items.First(i => i.Id == itemId);
            var list = store.FindList(card.ListId)!;
            var index = IndexOf(card) + 1;
            scope.Touch(card);
            checklist.Items.Remove(item);
            var created = CardOps.Create(scope, list, item.Text, index);
            created.DueDate = item.DueDate;
            created.Description = $"Created from a checklist item of #{card.Number} {card.Title}.";
            if (item.IsComplete) CardOps.SetComplete(scope, created, true);
            return created;
        });

    private void ChecklistEdit(TaskCard card, string label, Action<ChangeScope, Checklist> edit, string checklistId) =>
        store.Mutate(label, scope =>
        {
            var checklist = card.Checklists.Find(c => c.Id == checklistId);
            if (checklist is null) return;
            scope.Touch(card);
            edit(scope, checklist);
        });

    // ------------------------------------------------------------ comments

    public Comment? AddComment(TaskCard card, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return store.Mutate("Add comment", scope =>
        {
            scope.Touch(card);
            var comment = new Comment { Text = text.Trim(), CreatedAt = scope.Now };
            card.Comments.Add(comment);
            scope.Log(card.BoardId, card.Id, ActivityAction.CommentAdded, card.Title, null, Shorten(comment.Text));
            return comment;
        });
    }

    public void EditComment(TaskCard card, string commentId, string text) =>
        store.Mutate("Edit comment", scope =>
        {
            var comment = card.Comments.Find(c => c.Id == commentId);
            if (comment is null || string.IsNullOrWhiteSpace(text) || comment.Text == text.Trim()) return;
            scope.Touch(card);
            comment.Text = text.Trim();
            comment.EditedAt = scope.Now;
        });

    public void DeleteComment(TaskCard card, string commentId) =>
        store.Mutate("Delete comment", scope =>
        {
            scope.Touch(card);
            card.Comments.RemoveAll(c => c.Id == commentId);
        });

    // ------------------------------------------------------------ attachments

    public Attachment AddAttachment(TaskCard card, Attachment attachment) =>
        store.Mutate("Add attachment", scope =>
        {
            scope.Touch(card);
            if (attachment.AddedAt == default) attachment.AddedAt = scope.Now;
            card.Attachments.Add(attachment);
            scope.Log(card.BoardId, card.Id, ActivityAction.AttachmentAdded, card.Title, null, attachment.Name);
            return attachment;
        });

    public Attachment AddLink(TaskCard card, string url, string? name)
    {
        if (!Links.TryNormalize(url, out var normalized)) throw new ArgumentException("Enter a full http:// or https:// address.", nameof(url));
        return AddAttachment(card, new Attachment
        {
            Kind = AttachmentKind.Link,
            Url = normalized,
            Name = string.IsNullOrWhiteSpace(name) ? Links.Describe(normalized) : name.Trim(),
            ContentType = "text/uri-list",
        });
    }

    public void RemoveAttachment(TaskCard card, string attachmentId) =>
        store.Mutate("Remove attachment", scope =>
        {
            var attachment = card.Attachments.Find(a => a.Id == attachmentId);
            if (attachment is null) return;
            scope.Touch(card);
            card.Attachments.Remove(attachment);
            scope.Log(card.BoardId, card.Id, ActivityAction.AttachmentRemoved, card.Title, attachment.Name, null);
        });

    // ------------------------------------------------------------ recurrence

    public void SetRecurrence(TaskCard card, RecurrenceRule? rule) =>
        store.Mutate("Change recurrence", scope =>
        {
            scope.Touch(card);
            if (rule is not null) rule.DayOfMonth = MonthlyAnchor(rule);
            card.Recurrence = rule;
        });

    /// <summary>
    /// The day a monthly rule repeats on. It keeps an existing anchor while the next date still matches it (the
    /// 31st shown as Feb 28 stays the 31st) and otherwise takes the day of the chosen next date.
    /// </summary>
    private static int? MonthlyAnchor(RecurrenceRule rule)
    {
        if (rule.Frequency != RecurrenceFrequency.Monthly) return null;
        var next = rule.NextOccurrence;
        if (rule.DayOfMonth is { } day and >= 1 and <= 31 && Math.Min(day, DateTime.DaysInMonth(next.Year, next.Month)) == next.Day) return day;
        return next.Day;
    }

    private static string Shorten(string text) => text.Length <= 120 ? text : text[..120] + "…";
}
