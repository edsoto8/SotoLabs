using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class AutomationTests
{
    [Fact]
    public void EnterDone_MarksComplete_LeaveDone_MarksIncomplete()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Move(card, app.List("Done").Id, 0);
        var done = app.Card(card.Id);
        Assert.True(done.IsComplete);
        Assert.Equal(app.Clock.Now, done.CompletedAt);
        Assert.Contains(app.ActivityOf(card), a => a.Action == ActivityAction.AutomationApplied && a.NewValue == "When a card is moved into “Done”, mark it complete.");

        app.Cards.Move(done, app.List("Review").Id, 0);
        Assert.False(app.Card(card.Id).IsComplete);
        Assert.Null(app.Card(card.Id).CompletedAt);
    }

    [Fact]
    public void LeaveDone_ByMovingToAnotherBoard_MarksIncomplete()
    {
        // The source board's "moved out of Done -> mark incomplete" rule must apply to cross-board moves too.
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        var card = app.AddCard("To Do", "A");
        app.Cards.Move(card, app.List("Done").Id, 0);
        Assert.True(app.Card(card.Id).IsComplete);
        app.Cards.Move(app.Card(card.Id), app.Store.ListsOf(other.Id)[1].Id, 0);
        Assert.False(app.Card(card.Id).IsComplete);
    }

    [Fact]
    public void MovingWithinDone_DoesNotFireRules()
    {
        var app = new TestApp();
        var a = app.AddCard("Done", "A");
        app.AddCard("Done", "B");
        app.Cards.SetComplete(a, false);
        app.Cards.Move(app.Card(a.Id), app.List("Done").Id, 1);
        Assert.False(app.Card(a.Id).IsComplete);
    }

    [Fact]
    public void CreatingACardInDone_DoesNotComplete()
    {
        // Rules trigger on moves, not on creation.
        var app = new TestApp();
        Assert.False(app.AddCard("Done", "A").IsComplete);
    }

    [Fact]
    public void AddLabel_OnEnteringList()
    {
        var app = new TestApp();
        var testing = app.LabelId("Testing");
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.AddLabel, app.List("Review").Id, label: testing));
        var card = app.AddCard("To Do", "A");
        app.Cards.Move(card, app.List("Review").Id, 0);
        Assert.Equal([testing], app.Card(card.Id).LabelIds);
        Assert.Contains(app.ActivityOf(card), a => a.Action == ActivityAction.LabelAdded && a.NewValue == "Testing");
        // Entering again with the label already present changes nothing more.
        app.Cards.Move(app.Card(card.Id), app.List("To Do").Id, 0);
        app.Cards.Move(app.Card(card.Id), app.List("Review").Id, 0);
        Assert.Equal([testing], app.Card(card.Id).LabelIds);
    }

    [Fact]
    public void RemoveLabel_OnLeavingList()
    {
        var app = new TestApp();
        var bug = app.LabelId("Bug");
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardLeavesList, RuleAction.RemoveLabel, app.List("In Progress").Id, label: bug));
        var card = app.AddCard("In Progress", "A");
        app.Cards.ToggleLabel(card, bug);
        app.Cards.Move(app.Card(card.Id), app.List("Review").Id, 0);
        Assert.Empty(app.Card(card.Id).LabelIds);
    }

    [Fact]
    public void ChecklistCompleted_MarksCardComplete()
    {
        var app = new TestApp();
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.ChecklistCompleted, RuleAction.MarkComplete));
        var card = app.AddCard("To Do", "A");
        var cl = app.Cards.AddChecklist(card, "CL");
        var one = app.Cards.AddItem(app.Card(card.Id), cl.Id, "one")!;
        var two = app.Cards.AddItem(app.Card(card.Id), cl.Id, "two")!;
        app.Cards.ToggleItem(app.Card(card.Id), cl.Id, one.Id);
        Assert.False(app.Card(card.Id).IsComplete);
        app.Cards.ToggleItem(app.Card(card.Id), cl.Id, two.Id);
        Assert.True(app.Card(card.Id).IsComplete);
        // One undo reverts the toggle and the automation.
        app.Store.Undo();
        Assert.False(app.Card(card.Id).IsComplete);
        Assert.False(app.Card(card.Id).Checklists[0].Items[1].IsComplete);
    }

    [Fact]
    public void CardCompleted_SetDueInDays()
    {
        var app = new TestApp();
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.SetDueInDays, days: 3));
        var card = app.AddCard("To Do", "A");
        app.Cards.SetDates(card, null, new DateOnly(2026, 1, 1), new TimeOnly(10, 0));
        app.Cards.SetComplete(app.Card(card.Id), true);
        Assert.Equal(new DateOnly(2026, 3, 13), app.Card(card.Id).DueDate);
        Assert.Null(app.Card(card.Id).DueTime);
        // Reopening does not fire a "completed" rule.
        app.Clock.Advance(TimeSpan.FromDays(1));
        app.Cards.SetComplete(app.Card(card.Id), false);
        Assert.Equal(new DateOnly(2026, 3, 13), app.Card(card.Id).DueDate);
    }

    [Fact]
    public void MoveToList_Rule()
    {
        var app = new TestApp();
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.MoveToList, actionList: app.List("Done").Id));
        app.AddCard("Done", "Already there");
        var card = app.AddCard("To Do", "A");
        app.Cards.SetComplete(card, true);
        Assert.Equal(app.List("Done").Id, app.Card(card.Id).ListId);
        Assert.Equal(["Already there", "A"], app.TitlesIn("Done")); // appended at the end
        Assert.True(app.Card(card.Id).IsComplete);
    }

    [Fact]
    public void MoveToList_ToArchivedOrForeignList_IsIgnored()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.MoveToList, actionList: app.Store.ListsOf(other.Id)[0].Id));
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.MoveToList, actionList: app.List("Review").Id));
        app.Lists.Archive(app.List("Review"));
        var card = app.AddCard("To Do", "A");
        app.Cards.SetComplete(card, true);
        Assert.Equal(app.List("To Do").Id, app.Card(card.Id).ListId);
    }

    [Fact]
    public void DisabledRules_DoNotFire()
    {
        var app = new TestApp();
        foreach (var rule in app.CurrentBoard().Rules.ToList()) app.Boards.SetRuleEnabled(app.CurrentBoard(), rule.Id, false);
        var card = app.AddCard("To Do", "A");
        app.Cards.Move(card, app.List("Done").Id, 0);
        Assert.False(app.Card(card.Id).IsComplete);
        Assert.DoesNotContain(app.ActivityOf(card), a => a.Action == ActivityAction.AutomationApplied);
    }

    [Fact]
    public void TwoRulesMovingBackAndForth_Terminate()
    {
        var app = new TestApp();
        var a = app.List("To Do").Id;
        var b = app.List("In Progress").Id;
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.MoveToList, a, b));
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.MoveToList, b, a));
        var card = app.AddCard("Backlog", "Ping-pong");

        app.Cards.Move(card, a, 0); // must return

        var final = app.Card(card.Id);
        Assert.Equal(a, final.ListId); // To Do → In Progress (rule 1) → To Do (rule 2); rule 1 may not fire twice
        Assert.Equal(2, app.ActivityOf(card).Count(x => x.Action == ActivityAction.AutomationApplied));
        Assert.Single(app.Store.ActiveCardsIn(a));
        Assert.Empty(app.Store.ActiveCardsIn(b));
        app.Store.Undo();
        Assert.Equal(app.List("Backlog").Id, app.Card(card.Id).ListId);
    }

    [Fact]
    public void LongRuleChain_IsCappedPerOperation()
    {
        var app = new TestApp();
        var lists = Enumerable.Range(0, 130).Select(i => app.Lists.Create(app.Board.Id, "L" + i)).ToList();
        for (var i = 0; i < lists.Count - 1; i++)
            app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.MoveToList, lists[i].Id, lists[i + 1].Id));
        var card = app.AddCard("Backlog", "Chain");

        app.Cards.Move(card, lists[0].Id, 0);

        var firings = app.ActivityOf(card).Count(x => x.Action == ActivityAction.AutomationApplied);
        Assert.Equal(AutomationEngine.MaxFiringsPerOperation, firings);
        Assert.Equal(lists[AutomationEngine.MaxFiringsPerOperation].Id, app.Card(card.Id).ListId);
    }

    [Fact]
    public void RulesOnlyApplyToTheirBoard()
    {
        var app = new TestApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        foreach (var r in app.Store.FindBoard(other.Id)!.Rules.ToList()) app.Boards.DeleteRule(app.Store.FindBoard(other.Id)!, r.Id);
        var otherLists = app.Store.ListsOf(other.Id);
        var card = app.Cards.Create(otherLists[0].Id, "A");
        app.Cards.Move(card, otherLists[^1].Id, 0);
        Assert.False(app.Card(card.Id).IsComplete);
    }

    [Fact]
    public void ArchivedCard_IsNotProcessed()
    {
        var app = new TestApp();
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardCompleted, RuleAction.AddLabel, label: app.LabelId("Bug")));
        var card = app.AddCard("To Do", "A");
        app.Store.Mutate("complete and archive", scope =>
        {
            CardOps.SetComplete(scope, app.Card(card.Id), true);
            CardOps.Archive(scope, app.Card(card.Id), true);
        });
        Assert.Empty(app.Card(card.Id).LabelIds);
    }

    // ------------------------------------------------------------ time based

    private static (TestApp App, TaskCard Card, string Label, AutomationRule Rule) Overdue()
    {
        var app = new TestApp();
        var label = app.Boards.AddLabel(app.Board, "Overdue", "red").Id;
        var rule = app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardOverdue, RuleAction.AddLabel, label: label));
        var card = app.AddCard("To Do", "Late");
        app.Cards.SetDates(card, null, new DateOnly(2026, 3, 12), null);
        return (app, app.Card(card.Id), label, rule);
    }

    [Fact]
    public void EvaluateTimeBased_NotYetOverdue_DoesNothing()
    {
        var (app, card, _, _) = Overdue();
        Assert.Equal(0, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Empty(app.Card(card.Id).LabelIds);
    }

    [Fact]
    public void EvaluateTimeBased_AppliesOnce_NotAgainAfterUserRemovesLabel_UntilDueDateChanges()
    {
        var (app, card, label, rule) = Overdue();
        app.Clock.Now = new DateTimeOffset(2026, 3, 13, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal(1, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Equal([label], app.Card(card.Id).LabelIds);
        Assert.Contains(rule.Id, app.Card(card.Id).AutomationMarks);

        Assert.Equal(0, AutomationEngine.EvaluateTimeBased(app.Store));

        app.Cards.ToggleLabel(app.Card(card.Id), label); // user removes it
        Assert.Equal(0, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Empty(app.Card(card.Id).LabelIds);

        app.Cards.SetDates(app.Card(card.Id), null, new DateOnly(2026, 3, 12), new TimeOnly(9, 0)); // due changes (still overdue)
        Assert.Empty(app.Card(card.Id).AutomationMarks);
        Assert.Equal(1, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Equal([label], app.Card(card.Id).LabelIds);
    }

    [Fact]
    public void EvaluateTimeBased_IsNotUndoable_AndSkipsCompleteDisabledAndArchived()
    {
        var (app, card, _, rule) = Overdue();
        var complete = app.AddCard("To Do", "Complete");
        app.Cards.SetDates(complete, null, new DateOnly(2026, 3, 1), null);
        app.Cards.SetComplete(app.Card(complete.Id), true);
        var archived = app.AddCard("To Do", "Archived");
        app.Cards.SetDates(archived, null, new DateOnly(2026, 3, 1), null);
        app.Cards.Archive(app.Card(archived.Id));
        app.Clock.Now = new DateTimeOffset(2026, 3, 20, 8, 0, 0, TimeSpan.Zero);
        var undoLabel = app.Store.UndoLabel;

        app.Boards.SetRuleEnabled(app.CurrentBoard(), rule.Id, false);
        Assert.Equal(0, AutomationEngine.EvaluateTimeBased(app.Store));
        app.Boards.SetRuleEnabled(app.CurrentBoard(), rule.Id, true);
        undoLabel = app.Store.UndoLabel;

        Assert.Equal(1, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Equal(undoLabel, app.Store.UndoLabel);
        Assert.Single(app.Card(card.Id).LabelIds);
        Assert.Empty(app.Card(complete.Id).LabelIds);
        Assert.Empty(app.Card(archived.Id).LabelIds);
    }

    [Fact]
    public void EvaluateTimeBased_ArchivedBoardIsSkipped()
    {
        var (app, card, _, _) = Overdue();
        app.Boards.Archive(app.CurrentBoard());
        app.Clock.Now = new DateTimeOffset(2026, 3, 20, 8, 0, 0, TimeSpan.Zero);
        Assert.Equal(0, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Empty(app.Card(card.Id).LabelIds);
    }

    [Fact]
    public void EvaluateTimeBased_MoveToListAction_FiresMoveRulesToo()
    {
        var app = new TestApp();
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardOverdue, RuleAction.MoveToList, actionList: app.List("Review").Id));
        var testing = app.LabelId("Testing");
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.AddLabel, app.List("Review").Id, label: testing));
        var card = app.AddCard("To Do", "Late");
        app.Cards.SetDates(card, null, new DateOnly(2026, 3, 1), null);
        Assert.Equal(1, AutomationEngine.EvaluateTimeBased(app.Store));
        Assert.Equal(app.List("Review").Id, app.Card(card.Id).ListId);
        Assert.Equal([testing], app.Card(card.Id).LabelIds);
    }
}
