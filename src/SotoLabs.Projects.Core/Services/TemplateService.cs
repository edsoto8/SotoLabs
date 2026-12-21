using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Built-in and custom board templates. Creating a board copies the template; templates are never modified by use.</summary>
public sealed class TemplateService(ProjectStore store)
{
    public IReadOnlyList<BoardTemplate> All() =>
        Defaults.BuiltInTemplates
            .Concat(store.Templates.Values.OrderBy(t => t.CreatedAt))
            .ToList();

    public static BoardTemplate? Find(ProjectStore store, string? id) =>
        id is null ? null : Defaults.BuiltInTemplates.FirstOrDefault(t => t.Id == id) ?? store.FindTemplate(id);

    /// <summary>Saves a board's structure (lists, labels, fields, rules and optionally its cards) as a custom template.</summary>
    public BoardTemplate SaveBoardAsTemplate(Board board, string name, string description, bool includeCards)
    {
        var lists = store.ActiveListsOf(board.Id);
        var listIndex = lists.Select((l, i) => (l.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var template = new BoardTemplate
        {
            Name = string.IsNullOrWhiteSpace(name) ? board.Name + " template" : name.Trim(),
            Description = description.Trim(),
            BackgroundColor = board.BackgroundColor,
            Lists = lists.Select(l => l.Name).ToList(),
            Labels = board.Labels.Select(l => new Label { Id = l.Id, Name = l.Name, Color = l.Color }).ToList(),
            CustomFields = board.CustomFields.Select(f => new CustomFieldDefinition
            {
                Id = f.Id, Name = f.Name, Type = f.Type, Options = [.. f.Options], ShowOnCard = f.ShowOnCard,
            }).ToList(),
            Rules = board.Rules
                .Select(r => new AutomationRule
                {
                    Enabled = r.Enabled,
                    Trigger = r.Trigger,
                    Action = r.Action,
                    Days = r.Days,
                    ActionLabelId = r.ActionLabelId,
                    TriggerListId = ToIndex(r.TriggerListId),
                    ActionListId = ToIndex(r.ActionListId),
                })
                .ToList(),
        };
        if (includeCards)
        {
            foreach (var list in lists)
            {
                foreach (var card in store.ActiveCardsIn(list.Id))
                {
                    template.Cards.Add(new TemplateCard
                    {
                        ListIndex = listIndex[list.Id],
                        Title = card.Title,
                        Description = card.Description,
                        LabelIds = [.. card.LabelIds],
                        Priority = card.Priority,
                        Subtasks = card.Subtasks.Select(s => new Subtask { Title = s.Title, Notes = s.Notes }).ToList(),
                        Checklists = card.Checklists.Select(c => new Checklist
                        {
                            Title = c.Title,
                            Items = c.Items.Select(i => new ChecklistItem { Text = i.Text }).ToList(),
                        }).ToList(),
                    });
                }
            }
        }
        return store.Mutate("Save template", scope => scope.Add(template));

        string? ToIndex(string? listId) =>
            listId is not null && listIndex.TryGetValue(listId, out var i) ? i.ToString(CultureInfo.InvariantCulture) : null;
    }

    public void Rename(BoardTemplate template, string name, string description)
    {
        if (template.IsBuiltIn) return;
        store.Mutate("Edit template", scope =>
        {
            scope.Touch(template);
            if (!string.IsNullOrWhiteSpace(name)) template.Name = name.Trim();
            template.Description = description.Trim();
        });
    }

    public void Delete(BoardTemplate template)
    {
        if (template.IsBuiltIn) return;
        store.Mutate("Delete template", scope => scope.Remove(template));
    }

    /// <summary>Creates a new board from a template inside a scope. Every id is freshly generated.</summary>
    public static Board Instantiate(ChangeScope scope, BoardTemplate template, string workspaceId, string name, bool includeCards = true)
    {
        var store = scope.Store;
        var labelMap = template.Labels.ToDictionary(l => l.Id, _ => Ids.New());
        var fieldMap = template.CustomFields.ToDictionary(f => f.Id, _ => Ids.New());
        var board = new Board
        {
            WorkspaceId = workspaceId,
            Name = name.Trim(),
            Description = template.IsBuiltIn ? "" : template.Description,
            BackgroundColor = Palette.OrDefault(template.BackgroundColor),
            Position = Ordering.After(store.BoardsIn(workspaceId).Select(b => b.Position)),
            Labels = template.Labels.Select(l => new Label { Id = labelMap[l.Id], Name = l.Name, Color = l.Color }).ToList(),
            CustomFields = template.CustomFields.Select(f => new CustomFieldDefinition
            {
                Id = fieldMap[f.Id], Name = f.Name, Type = f.Type, Options = [.. f.Options], ShowOnCard = f.ShowOnCard,
            }).ToList(),
        };
        scope.Add(board);

        var lists = new List<BoardList>();
        for (var i = 0; i < template.Lists.Count; i++)
        {
            var list = new BoardList { BoardId = board.Id, Name = template.Lists[i], Position = (i + 1) * Ordering.Step };
            scope.Add(list);
            lists.Add(list);
        }

        string? ListId(string? index) =>
            int.TryParse(index, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < lists.Count ? lists[i].Id : null;

        foreach (var rule in template.Rules)
        {
            var copy = new AutomationRule
            {
                Enabled = rule.Enabled,
                Trigger = rule.Trigger,
                Action = rule.Action,
                Days = rule.Days,
                TriggerListId = ListId(rule.TriggerListId),
                ActionListId = ListId(rule.ActionListId),
                ActionLabelId = rule.ActionLabelId is not null && labelMap.TryGetValue(rule.ActionLabelId, out var l) ? l : null,
            };
            var needsList = copy.Trigger is RuleTrigger.CardEntersList or RuleTrigger.CardLeavesList;
            if (needsList && copy.TriggerListId is null) continue;
            board.Rules.Add(copy);
        }

        if (includeCards)
        {
            var counts = new int[lists.Count];
            foreach (var t in template.Cards)
            {
                if (t.ListIndex < 0 || t.ListIndex >= lists.Count) continue;
                var card = new TaskCard
                {
                    BoardId = board.Id,
                    ListId = lists[t.ListIndex].Id,
                    Number = board.NextCardNumber++,
                    Title = t.Title,
                    Description = t.Description,
                    Priority = t.Priority,
                    LabelIds = t.LabelIds.Where(labelMap.ContainsKey).Select(id => labelMap[id]).ToList(),
                    Position = ++counts[t.ListIndex] * Ordering.Step,
                    Subtasks = t.Subtasks.Select(s => new Subtask { Title = s.Title, Notes = s.Notes, CreatedAt = scope.Now }).ToList(),
                    Checklists = t.Checklists.Select(c => new Checklist
                    {
                        Title = c.Title,
                        Items = c.Items.Select(i => new ChecklistItem { Text = i.Text }).ToList(),
                    }).ToList(),
                };
                scope.Add(card);
            }
        }
        scope.Log(board.Id, null, ActivityAction.BoardCreated, board.Name, null, template.Name);
        return board;
    }
}
