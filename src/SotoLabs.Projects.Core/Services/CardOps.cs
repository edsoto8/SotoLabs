using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>
/// Card changes that run inside an existing <see cref="ChangeScope"/>. Shared by <see cref="CardService"/>,
/// automation, recurrence and importers so activity and events are recorded the same way everywhere.
/// </summary>
public static class CardOps
{
    public static TaskCard Create(ChangeScope scope, BoardList list, string title, int? index = null)
    {
        var store = scope.Store;
        var board = store.FindBoard(list.BoardId) ?? throw new InvalidOperationException("List has no board.");
        scope.Touch(board);
        var card = new TaskCard
        {
            BoardId = board.Id,
            ListId = list.Id,
            Title = title.Trim(),
            Number = board.NextCardNumber++,
        };
        var siblings = store.ActiveCardsIn(list.Id);
        scope.Add(card);
        Ordering.Place(scope, card, siblings, index ?? siblings.Count, c => c.Position, (c, p) => c.Position = p);
        scope.Log(board.Id, card.Id, ActivityAction.CardCreated, card.Title, null, list.Name);
        scope.Raise(new CardCreatedEvent(card.Id));
        return card;
    }

    /// <summary>
    /// Applies an edit and records activity for each meaningful difference (title, description,
    /// priority, labels, dates, custom fields). Keystrokes are not edits: callers commit on blur/enter.
    /// </summary>
    public static void Edit(ChangeScope scope, TaskCard card, Action<TaskCard> edit)
    {
        scope.Touch(card);
        var title = card.Title;
        var description = card.Description;
        var priority = card.Priority;
        var labels = card.LabelIds.ToList();
        var start = card.StartDate;
        var due = card.DueDate;
        var dueTime = card.DueTime;
        var fields = new Dictionary<string, string>(card.CustomFieldValues);

        edit(card);
        card.Title = card.Title.Trim();
        if (card.Title.Length == 0) card.Title = title;

        if (card.Title != title)
            scope.Log(card.BoardId, card.Id, ActivityAction.TitleChanged, card.Title, title, card.Title);
        if (card.Description != description)
            scope.Log(card.BoardId, card.Id, ActivityAction.DescriptionChanged, card.Title, Truncate(description), Truncate(card.Description));
        if (card.Priority != priority)
            scope.Log(card.BoardId, card.Id, ActivityAction.PriorityChanged, card.Title, priority.ToString(), card.Priority.ToString());

        var board = scope.Store.FindBoard(card.BoardId);
        foreach (var added in card.LabelIds.Except(labels))
            scope.Log(card.BoardId, card.Id, ActivityAction.LabelAdded, card.Title, null, board?.FindLabel(added)?.Name ?? added);
        foreach (var removed in labels.Except(card.LabelIds))
            scope.Log(card.BoardId, card.Id, ActivityAction.LabelRemoved, card.Title, board?.FindLabel(removed)?.Name ?? removed, null);

        if (start != card.StartDate || due != card.DueDate || dueTime != card.DueTime)
        {
            scope.Log(card.BoardId, card.Id, ActivityAction.DatesChanged, card.Title,
                DescribeDates(start, due, dueTime), DescribeDates(card.StartDate, card.DueDate, card.DueTime));
            // A new due date means an "overdue" rule may apply again.
            if (due != card.DueDate || dueTime != card.DueTime) card.AutomationMarks.Clear();
        }

        foreach (var key in fields.Keys.Union(card.CustomFieldValues.Keys))
        {
            fields.TryGetValue(key, out var oldValue);
            card.CustomFieldValues.TryGetValue(key, out var newValue);
            if (oldValue != newValue)
                scope.Log(card.BoardId, card.Id, ActivityAction.CustomFieldChanged, board?.FindField(key)?.Name ?? key, oldValue, newValue);
        }
    }

    public static void SetComplete(ChangeScope scope, TaskCard card, bool complete)
    {
        if (card.IsComplete == complete) return;
        scope.Touch(card);
        card.IsComplete = complete;
        card.CompletedAt = complete ? scope.Now : null;
        scope.Log(card.BoardId, card.Id, complete ? ActivityAction.CardCompleted : ActivityAction.CardReopened, card.Title);
        scope.Raise(new CardCompletionChangedEvent(card.Id, complete));
    }

    /// <summary>Moves a card to <paramref name="index"/> in a list (any board). Labels are mapped by name across boards.</summary>
    public static void Move(ChangeScope scope, TaskCard card, BoardList target, int index)
    {
        var store = scope.Store;
        var fromListId = card.ListId;
        var fromList = store.FindList(fromListId);
        scope.Touch(card);
        if (target.BoardId != card.BoardId)
        {
            var sourceBoard = store.FindBoard(card.BoardId);
            var targetBoard = store.FindBoard(target.BoardId) ?? throw new InvalidOperationException("Target list has no board.");
            scope.Touch(targetBoard);
            card.LabelIds = MapLabels(scope, sourceBoard, targetBoard, card.LabelIds);
            card.CustomFieldValues = MapFields(sourceBoard, targetBoard, card.CustomFieldValues);
            card.Number = targetBoard.NextCardNumber++;
            card.BoardId = targetBoard.Id;
            card.AutomationMarks.Clear();
        }
        card.ListId = target.Id;
        var siblings = store.ActiveCardsIn(target.Id).Where(c => c.Id != card.Id).ToList();
        Ordering.Place(scope, card, siblings, index, c => c.Position, (c, p) => c.Position = p);
        if (fromListId != target.Id)
        {
            scope.Log(card.BoardId, card.Id, ActivityAction.CardMoved, card.Title, fromList?.Name, target.Name);
            scope.Raise(new CardMovedEvent(card.Id, fromListId, target.Id));
        }
    }

    /// <summary>Copies a card into a list. Comments and activity are not copied; subtasks, checklists and attachments are.</summary>
    public static TaskCard Copy(ChangeScope scope, TaskCard source, BoardList target, int index, string? title = null, string? id = null)
    {
        var store = scope.Store;
        var copy = ProjectJson.Clone(source);
        copy.Id = id ?? Ids.New();
        copy.CreatedAt = default;
        copy.Title = title ?? source.Title;
        copy.Comments = [];
        copy.IsArchived = false;
        copy.ArchivedAt = null;
        copy.AutomationMarks = [];
        copy.Recurrence = null;
        copy.RecurrenceSourceId = null;
        copy.OccurrenceDate = null;
        foreach (var subtask in copy.Subtasks) subtask.Id = Ids.New();
        foreach (var checklist in copy.Checklists)
        {
            checklist.Id = Ids.New();
            foreach (var item in checklist.Items) item.Id = Ids.New();
        }
        foreach (var attachment in copy.Attachments) attachment.Id = Ids.New();

        var targetBoard = store.FindBoard(target.BoardId)!;
        scope.Touch(targetBoard);
        if (targetBoard.Id != source.BoardId)
        {
            var sourceBoard = store.FindBoard(source.BoardId);
            copy.LabelIds = MapLabels(scope, sourceBoard, targetBoard, copy.LabelIds);
            copy.CustomFieldValues = MapFields(sourceBoard, targetBoard, copy.CustomFieldValues);
        }
        copy.BoardId = targetBoard.Id;
        copy.ListId = target.Id;
        copy.Number = targetBoard.NextCardNumber++;
        var siblings = store.ActiveCardsIn(target.Id);
        scope.Add(copy);
        Ordering.Place(scope, copy, siblings, index, c => c.Position, (c, p) => c.Position = p);
        scope.Log(copy.BoardId, copy.Id, ActivityAction.CardCreated, copy.Title, $"Copied from #{source.Number}", target.Name);
        scope.Raise(new CardCreatedEvent(copy.Id));
        return copy;
    }

    public static void Archive(ChangeScope scope, TaskCard card, bool archived)
    {
        if (card.IsArchived == archived) return;
        scope.Touch(card);
        card.IsArchived = archived;
        card.ArchivedAt = archived ? scope.Now : null;
        if (!archived)
        {
            // Restore into the original list if it still exists, else the board's first open list.
            var list = scope.Store.FindList(card.ListId);
            if (list is null || list.IsArchived)
            {
                var fallback = scope.Store.ActiveListsOf(card.BoardId).FirstOrDefault();
                if (fallback is not null) card.ListId = fallback.Id;
            }
        }
        scope.Log(card.BoardId, card.Id, archived ? ActivityAction.CardArchived : ActivityAction.CardRestored, card.Title);
    }

    /// <summary>Raises <see cref="ChecklistCompletedEvent"/> when the card's checklists just became complete.</summary>
    internal static void NoteChecklistProgress(ChangeScope scope, TaskCard card, bool wasAllDone)
    {
        var (done, total) = card.ChecklistProgress();
        if (total > 0 && done == total && !wasAllDone) scope.Raise(new ChecklistCompletedEvent(card.Id));
    }

    internal static bool AllChecklistsDone(TaskCard card)
    {
        var (done, total) = card.ChecklistProgress();
        return total > 0 && done == total;
    }

    /// <summary>Maps label ids from one board to another by name, creating missing labels on the target.</summary>
    public static List<string> MapLabels(ChangeScope scope, Board? source, Board target, IEnumerable<string> labelIds)
    {
        var result = new List<string>();
        foreach (var id in labelIds)
        {
            var label = source?.FindLabel(id);
            if (label is null) continue;
            var match = target.Labels.Find(l => string.Equals(l.Name, label.Name, StringComparison.OrdinalIgnoreCase) && l.Color == label.Color)
                ?? target.Labels.Find(l => string.Equals(l.Name, label.Name, StringComparison.OrdinalIgnoreCase) && l.Name.Length > 0);
            if (match is null)
            {
                scope.Touch(target);
                match = new Label { Name = label.Name, Color = label.Color };
                target.Labels.Add(match);
            }
            if (!result.Contains(match.Id)) result.Add(match.Id);
        }
        return result;
    }

    /// <summary>Maps custom field values to same-named, same-typed fields on another board; others are dropped.</summary>
    public static Dictionary<string, string> MapFields(Board? source, Board target, Dictionary<string, string> values)
    {
        var result = new Dictionary<string, string>();
        foreach (var (id, value) in values)
        {
            var field = source?.FindField(id);
            if (field is null) continue;
            var match = target.CustomFields.Find(f => f.Type == field.Type && string.Equals(f.Name, field.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) result[match.Id] = value;
        }
        return result;
    }

    private static string? Truncate(string? text) =>
        text is null ? null : text.Length <= 200 ? text : text[..200] + "…";

    private static string? DescribeDates(DateOnly? start, DateOnly? due, TimeOnly? time)
    {
        if (start is null && due is null) return null;
        var parts = new List<string>();
        if (start is { } s) parts.Add("Start " + s.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (due is { } d) parts.Add("Due " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (time is { } t ? " " + t.ToString("HH:mm", CultureInfo.InvariantCulture) : ""));
        return string.Join(", ", parts);
    }
}
