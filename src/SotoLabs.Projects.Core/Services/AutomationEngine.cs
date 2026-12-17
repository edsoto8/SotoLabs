using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.Services;

/// <summary>
/// Runs board rules in response to the events of a change, inside the same scope (so one undo reverts the
/// user's change and everything automation did because of it). Loops are impossible: each rule can fire
/// at most once per card per user operation, and the total number of firings is capped.
/// </summary>
public sealed class AutomationEngine : IScopeProcessor
{
    public const int MaxFiringsPerOperation = 100;

    public void Process(ChangeScope scope)
    {
        var store = scope.Store;
        var fired = new HashSet<(string RuleId, string CardId)>();
        var firings = 0;
        for (var i = 0; i < scope.Events.Count && firings < MaxFiringsPerOperation; i++)
        {
            var e = scope.Events[i];
            var card = store.FindCard(e.CardId);
            if (card is null || card.IsArchived) continue;
            var board = store.FindBoard(card.BoardId);
            if (board is null) continue;
            foreach (var rule in board.Rules.ToList())
            {
                if (!rule.Enabled || !Matches(rule, e)) continue;
                if (!fired.Add((rule.Id, card.Id))) continue;
                if (++firings > MaxFiringsPerOperation) break;
                Apply(scope, board, rule, card);
            }

            // A card moved to another board has left a list of its old board: run that board's "leaves list"
            // rules too. Their actions may only use things that do not belong to the old board.
            if (e is CardMovedEvent moved && store.FindList(moved.FromListId) is { } fromList && fromList.BoardId != board.Id
                && store.FindBoard(fromList.BoardId) is { } sourceBoard)
            {
                foreach (var rule in sourceBoard.Rules.ToList())
                {
                    if (!rule.Enabled || rule.Trigger != RuleTrigger.CardLeavesList || rule.TriggerListId != moved.FromListId) continue;
                    if (rule.Action is not (RuleAction.MarkComplete or RuleAction.MarkIncomplete or RuleAction.SetDueInDays)) continue;
                    if (!fired.Add((rule.Id, card.Id))) continue;
                    if (++firings > MaxFiringsPerOperation) break;
                    Apply(scope, sourceBoard, rule, card);
                }
            }
        }
    }

    private static bool Matches(AutomationRule rule, DomainEvent e) => (rule.Trigger, e) switch
    {
        (RuleTrigger.CardEntersList, CardMovedEvent m) => m.ToListId == rule.TriggerListId,
        (RuleTrigger.CardLeavesList, CardMovedEvent m) => m.FromListId == rule.TriggerListId,
        (RuleTrigger.CardCompleted, CardCompletionChangedEvent c) => c.IsComplete,
        (RuleTrigger.ChecklistCompleted, ChecklistCompletedEvent) => true,
        _ => false,
    };

    /// <summary>Applies a rule's action to a card. Returns true if something changed.</summary>
    internal static bool Apply(ChangeScope scope, Board board, AutomationRule rule, TaskCard card)
    {
        var store = scope.Store;
        var before = ProjectJson.Serialize(card);
        switch (rule.Action)
        {
            case RuleAction.MarkComplete:
                CardOps.SetComplete(scope, card, true);
                break;
            case RuleAction.MarkIncomplete:
                CardOps.SetComplete(scope, card, false);
                break;
            case RuleAction.AddLabel when rule.ActionLabelId is { } add && board.FindLabel(add) is not null:
                if (!card.LabelIds.Contains(add)) CardOps.Edit(scope, card, c => c.LabelIds.Add(add));
                break;
            case RuleAction.RemoveLabel when rule.ActionLabelId is { } remove:
                if (card.LabelIds.Contains(remove)) CardOps.Edit(scope, card, c => c.LabelIds.Remove(remove));
                break;
            case RuleAction.SetDueInDays:
                var due = scope.Today.AddDays(Math.Max(0, rule.Days));
                if (card.DueDate != due || card.DueTime is not null)
                {
                    var marks = card.AutomationMarks.ToList();
                    CardOps.Edit(scope, card, c => { c.DueDate = due; c.DueTime = null; });
                    card.AutomationMarks = marks;
                }
                break;
            case RuleAction.MoveToList when store.FindList(rule.ActionListId) is { IsArchived: false } target && target.BoardId == card.BoardId:
                if (card.ListId != target.Id) CardOps.Move(scope, card, target, store.ActiveCardsIn(target.Id).Count);
                break;
        }
        var changed = ProjectJson.Serialize(card) != before;
        if (changed)
            scope.Log(card.BoardId, card.Id, ActivityAction.AutomationApplied, card.Title, null, BoardService.Describe(board, rule, store));
        return changed;
    }

    /// <summary>
    /// Applies "card becomes overdue" rules. Call when the app opens and periodically while it runs.
    /// Each rule applies once per card (until its due date changes). Not undoable. Returns the number of cards changed.
    /// </summary>
    public static int EvaluateTimeBased(ProjectStore store)
    {
        var now = store.Clock.Now;
        var work = new List<(Board Board, AutomationRule Rule, TaskCard Card)>();
        foreach (var board in store.Boards.Values)
        {
            if (board.IsArchived) continue;
            var rules = board.Rules.Where(r => r.Enabled && r.Trigger == RuleTrigger.CardOverdue).ToList();
            if (rules.Count == 0) continue;
            foreach (var card in store.VisibleCardsOf(board.Id))
            {
                if (!DueDates.IsOverdue(card, now)) continue;
                foreach (var rule in rules)
                {
                    if (!card.AutomationMarks.Contains(rule.Id)) work.Add((board, rule, card));
                }
            }
        }
        if (work.Count == 0) return 0;
        return store.Mutate("Automation", scope =>
        {
            var changed = new HashSet<string>();
            foreach (var (board, rule, card) in work)
            {
                if (Apply(scope, board, rule, card)) changed.Add(card.Id);
                scope.Touch(card);
                if (!card.AutomationMarks.Contains(rule.Id)) card.AutomationMarks.Add(rule.Id);
            }
            return changed.Count;
        }, undoable: false);
    }
}
