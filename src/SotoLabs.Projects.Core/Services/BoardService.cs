using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Board operations, including the board-level labels, custom fields and automation rules.</summary>
public sealed class BoardService(ProjectStore store)
{
    /// <summary>Creates a board from a template (built-in or custom). Templates are copied, never modified.</summary>
    public Board Create(string workspaceId, string name, string? templateId = null, bool includeTemplateCards = true, string? backgroundColor = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A board needs a name.", nameof(name));
        _ = store.FindWorkspace(workspaceId) ?? throw new ArgumentException("Unknown workspace.", nameof(workspaceId));
        var template = TemplateService.Find(store, templateId ?? Defaults.BasicTemplateId)
            ?? TemplateService.Find(store, Defaults.BasicTemplateId)!;
        return store.Mutate("Create board", scope =>
        {
            var board = TemplateService.Instantiate(scope, template, workspaceId, name, includeTemplateCards);
            if (Palette.IsValid(backgroundColor)) board.BackgroundColor = backgroundColor!;
            return board;
        });
    }

    public void Update(Board board, Action<Board> edit, string label = "Edit board") =>
        store.Mutate(label, scope =>
        {
            scope.Touch(board);
            edit(board);
            board.Name = string.IsNullOrWhiteSpace(board.Name) ? "Untitled board" : board.Name.Trim();
        });

    public void Rename(Board board, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == board.Name) return;
        Update(board, b => b.Name = name, "Rename board");
    }

    public void ToggleFavorite(Board board) => Update(board, b => b.IsFavorite = !b.IsFavorite, board.IsFavorite ? "Unstar board" : "Star board");

    public void Archive(Board board) =>
        store.Mutate("Archive board", scope =>
        {
            scope.Touch(board);
            board.IsArchived = true;
            board.ArchivedAt = scope.Now;
        });

    public void Restore(Board board) =>
        store.Mutate("Restore board", scope =>
        {
            scope.Touch(board);
            board.IsArchived = false;
            board.ArchivedAt = null;
            // If its workspace is gone, adopt the first workspace.
            if (store.FindWorkspace(board.WorkspaceId) is null)
                board.WorkspaceId = store.OrderedWorkspaces().FirstOrDefault()?.Id ?? board.WorkspaceId;
        });

    /// <summary>Permanently deletes a board with its lists and cards.</summary>
    public void Delete(Board board) => store.Mutate("Delete board", scope => DeleteIn(scope, board));

    internal static void DeleteIn(ChangeScope scope, Board board)
    {
        foreach (var card in scope.Store.CardsOf(board.Id).ToList()) scope.Remove(card);
        foreach (var list in scope.Store.ListsOf(board.Id).ToList()) scope.Remove(list);
        scope.Remove(board);
        // Permanently deleting a board also deletes its history (undo brings the board back without it).
        scope.DroppedBoards.Add(board.Id);
    }

    public void MoveToWorkspace(Board board, string workspaceId)
    {
        if (board.WorkspaceId == workspaceId) return;
        _ = store.FindWorkspace(workspaceId) ?? throw new ArgumentException("Unknown workspace.", nameof(workspaceId));
        store.Mutate("Move board", scope =>
        {
            var siblings = store.BoardsIn(workspaceId);
            scope.Touch(board);
            board.WorkspaceId = workspaceId;
            board.Position = Ordering.After(siblings.Select(b => b.Position));
        });
    }

    public void Reorder(Board board, int index) =>
        store.Mutate("Reorder boards", scope =>
        {
            var siblings = store.BoardsIn(board.WorkspaceId).Where(b => b.Id != board.Id && !b.IsArchived).ToList();
            Ordering.Place(scope, board, siblings, index, b => b.Position, (b, p) => b.Position = p);
        });

    public Board Duplicate(Board board, string? workspaceId = null, bool includeCards = true) =>
        store.Mutate("Duplicate board", scope => DuplicateIn(scope, board, workspaceId ?? board.WorkspaceId, board.Name + " (copy)", includeCards));

    internal static Board DuplicateIn(ChangeScope scope, Board board, string workspaceId, string name, bool includeCards)
    {
        var store = scope.Store;
        var copy = ProjectJson.Clone(board);
        copy.Id = Ids.New();
        copy.WorkspaceId = workspaceId;
        copy.Name = name;
        copy.CreatedAt = default;
        copy.IsFavorite = false;
        copy.IsArchived = false;
        copy.ArchivedAt = null;
        copy.Position = Ordering.After(store.BoardsIn(workspaceId).Select(b => b.Position));
        scope.Add(copy);

        var listMap = new Dictionary<string, string>();
        foreach (var list in store.ListsOf(board.Id).Where(l => !l.IsArchived).ToList())
        {
            var listCopy = ProjectJson.Clone(list);
            listCopy.Id = Ids.New();
            listCopy.BoardId = copy.Id;
            listCopy.CreatedAt = default;
            scope.Add(listCopy);
            listMap[list.Id] = listCopy.Id;
            if (!includeCards) continue;
            foreach (var card in store.CardsIn(list.Id).Where(c => !c.IsArchived).ToList())
            {
                var cardCopy = ProjectJson.Clone(card);
                cardCopy.Id = Ids.New();
                cardCopy.BoardId = copy.Id;
                cardCopy.ListId = listCopy.Id;
                cardCopy.CreatedAt = default;
                cardCopy.AutomationMarks = [];
                cardCopy.RecurrenceSourceId = null;
                cardCopy.OccurrenceDate = null;
                foreach (var subtask in cardCopy.Subtasks) subtask.Id = Ids.New();
                foreach (var checklist in cardCopy.Checklists)
                {
                    checklist.Id = Ids.New();
                    foreach (var item in checklist.Items) item.Id = Ids.New();
                }
                scope.Add(cardCopy);
            }
        }
        foreach (var rule in copy.Rules)
        {
            rule.Id = Ids.New();
            rule.TriggerListId = rule.TriggerListId is not null && listMap.TryGetValue(rule.TriggerListId, out var t) ? t : null;
            rule.ActionListId = rule.ActionListId is not null && listMap.TryGetValue(rule.ActionListId, out var a) ? a : null;
        }
        foreach (var card in store.CardsOf(copy.Id))
        {
            if (card.Recurrence?.TargetListId is { } target)
                card.Recurrence.TargetListId = listMap.TryGetValue(target, out var mapped) ? mapped : null;
        }
        scope.Log(copy.Id, null, ActivityAction.BoardCreated, copy.Name, board.Name);
        return copy;
    }

    // ------------------------------------------------------------ labels

    public Label AddLabel(Board board, string name, string color) =>
        store.Mutate("Add label", scope =>
        {
            scope.Touch(board);
            var label = new Label { Name = name.Trim(), Color = Palette.OrDefault(color) };
            board.Labels.Add(label);
            return label;
        });

    public void UpdateLabel(Board board, string labelId, string name, string color) =>
        store.Mutate("Edit label", scope =>
        {
            var label = board.FindLabel(labelId);
            if (label is null) return;
            scope.Touch(board);
            label.Name = name.Trim();
            label.Color = Palette.OrDefault(color);
        });

    /// <summary>Deletes a label and removes it from every card on the board.</summary>
    public void DeleteLabel(Board board, string labelId) =>
        store.Mutate("Delete label", scope =>
        {
            scope.Touch(board);
            board.Labels.RemoveAll(l => l.Id == labelId);
            foreach (var card in store.CardsOf(board.Id))
            {
                if (card.LabelIds.Contains(labelId)) scope.Touch(card).LabelIds.Remove(labelId);
            }
            foreach (var rule in board.Rules.Where(r => r.ActionLabelId == labelId).ToList()) board.Rules.Remove(rule);
        });

    // ------------------------------------------------------------ custom fields

    public CustomFieldDefinition AddField(Board board, string name, CustomFieldType type, IEnumerable<string>? options = null, bool showOnCard = false) =>
        store.Mutate("Add field", scope =>
        {
            scope.Touch(board);
            var field = new CustomFieldDefinition
            {
                Name = string.IsNullOrWhiteSpace(name) ? type.ToString() : name.Trim(),
                Type = type,
                Options = options?.Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList() ?? [],
                ShowOnCard = showOnCard,
            };
            board.CustomFields.Add(field);
            return field;
        });

    public void UpdateField(Board board, string fieldId, string name, IEnumerable<string> options, bool showOnCard) =>
        store.Mutate("Edit field", scope =>
        {
            var field = board.FindField(fieldId);
            if (field is null) return;
            scope.Touch(board);
            if (!string.IsNullOrWhiteSpace(name)) field.Name = name.Trim();
            field.Options = options.Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList();
            field.ShowOnCard = showOnCard;
        });

    public void MoveField(Board board, string fieldId, int index) =>
        store.Mutate("Reorder fields", scope =>
        {
            var field = board.FindField(fieldId);
            if (field is null) return;
            scope.Touch(board);
            board.CustomFields.Remove(field);
            board.CustomFields.Insert(Math.Clamp(index, 0, board.CustomFields.Count), field);
        });

    /// <summary>Deletes a field definition and its values on every card.</summary>
    public void DeleteField(Board board, string fieldId) =>
        store.Mutate("Delete field", scope =>
        {
            scope.Touch(board);
            board.CustomFields.RemoveAll(f => f.Id == fieldId);
            foreach (var card in store.CardsOf(board.Id))
            {
                if (card.CustomFieldValues.ContainsKey(fieldId)) scope.Touch(card).CustomFieldValues.Remove(fieldId);
            }
        });

    // ------------------------------------------------------------ automation rules

    public AutomationRule AddRule(Board board, AutomationRule rule) =>
        store.Mutate("Add rule", scope =>
        {
            scope.Touch(board).Rules.Add(rule);
            return rule;
        });

    public void UpdateRule(Board board, AutomationRule updated) =>
        store.Mutate("Edit rule", scope =>
        {
            var index = board.Rules.FindIndex(r => r.Id == updated.Id);
            if (index < 0) return;
            scope.Touch(board).Rules[index] = updated;
        });

    public void SetRuleEnabled(Board board, string ruleId, bool enabled) =>
        store.Mutate(enabled ? "Enable rule" : "Disable rule", scope =>
        {
            var rule = board.Rules.Find(r => r.Id == ruleId);
            if (rule is null) return;
            scope.Touch(board);
            rule.Enabled = enabled;
        });

    public void DeleteRule(Board board, string ruleId) =>
        store.Mutate("Delete rule", scope => scope.Touch(board).Rules.RemoveAll(r => r.Id == ruleId));

    public static string Describe(Board board, AutomationRule rule, ProjectStore store)
    {
        string ListName(string? id) => store.FindList(id)?.Name is { } n ? $"“{n}”" : "(missing list)";
        string LabelName(string? id) => board.FindLabel(id ?? "") is { } l ? $"“{(l.Name.Length > 0 ? l.Name : l.Color)}”" : "(missing label)";
        var when = rule.Trigger switch
        {
            RuleTrigger.CardEntersList => $"When a card is moved into {ListName(rule.TriggerListId)}",
            RuleTrigger.CardLeavesList => $"When a card is moved out of {ListName(rule.TriggerListId)}",
            RuleTrigger.CardCompleted => "When a card is marked complete",
            RuleTrigger.ChecklistCompleted => "When all checklist items of a card are complete",
            RuleTrigger.CardOverdue => "When a card becomes overdue",
            _ => rule.Trigger.ToString(),
        };
        var then = rule.Action switch
        {
            RuleAction.MarkComplete => "mark it complete",
            RuleAction.MarkIncomplete => "mark it incomplete",
            RuleAction.AddLabel => $"add the label {LabelName(rule.ActionLabelId)}",
            RuleAction.RemoveLabel => $"remove the label {LabelName(rule.ActionLabelId)}",
            RuleAction.SetDueInDays => $"set it due in {rule.Days.ToString(CultureInfo.InvariantCulture)} day{(rule.Days == 1 ? "" : "s")}",
            RuleAction.MoveToList => $"move it to {ListName(rule.ActionListId)}",
            _ => rule.Action.ToString(),
        };
        return $"{when}, {then}.";
    }
}
