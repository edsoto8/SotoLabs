using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class UndoRedoTests
{
    private static (TestApp App, TaskCard Card) WithCard()
    {
        var app = new TestApp();
        app.AddCard("To Do", "First");
        var card = app.AddCard("To Do", "Card");
        app.AddCard("To Do", "Last");
        var cl = app.Cards.AddChecklist(app.Card(card.Id), "CL");
        app.Cards.AddItem(app.Card(card.Id), cl.Id, "one");
        app.Cards.AddItem(app.Card(card.Id), cl.Id, "two");
        app.Cards.AddComment(app.Card(card.Id), "hello");
        return (app, app.Card(card.Id));
    }

    public static TheoryData<string> CardOperations => new()
    {
        "create", "rename", "description", "priority", "dates", "cover", "label", "field", "complete", "reopen",
        "move-within", "move-between", "move-board", "duplicate", "copy-to", "archive", "restore", "delete",
        "comment-add", "comment-edit", "comment-delete", "link-add", "link-remove",
        "checklist-add", "checklist-rename", "checklist-delete", "checklist-duplicate", "checklist-hide",
        "item-add", "item-edit", "item-toggle", "item-delete", "item-move", "item-move-across", "item-convert",
        "recurrence",
    };

    [Theory]
    [MemberData(nameof(CardOperations))]
    public void CardOperation_UndoesAndRedoesExactly(string operation)
    {
        var (app, card) = WithCard();
        var cl = card.Checklists[0];
        if (operation is "reopen") app.Cards.SetComplete(card, true);
        if (operation is "restore") app.Cards.Archive(card);
        if (operation is "comment-edit" or "comment-delete" or "link-remove" or "item-move-across")
        {
            app.Cards.AddLink(app.Card(card.Id), "https://example.com", "x");
            app.Cards.AddChecklist(app.Card(card.Id), "Second");
        }
        card = app.Card(card.Id);
        var field = operation == "field" ? app.Boards.AddField(app.CurrentBoard(), "F", CustomFieldType.Text) : null;
        var other = operation == "move-board" ? app.Boards.Create(app.Workspace.Id, "Other") : null;

        Qa.AssertUndoRedo(app, () =>
        {
            switch (operation)
            {
                case "create": app.AddCard("Review", "New"); break;
                case "rename": app.Cards.Rename(card, "Renamed"); break;
                case "description": app.Cards.SetDescription(card, "desc"); break;
                case "priority": app.Cards.SetPriority(card, Priority.High); break;
                case "dates": app.Cards.SetDates(card, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2), new TimeOnly(8, 0)); break;
                case "cover": app.Cards.SetCover(card, "red"); break;
                case "label": app.Cards.ToggleLabel(card, app.LabelId("Bug")); break;
                case "field": app.Cards.SetCustomField(card, field!.Id, "v"); break;
                case "complete": app.Cards.SetComplete(card, true); break;
                case "reopen": app.Cards.SetComplete(card, false); break;
                case "move-within": app.Cards.Move(card, card.ListId, 0); break;
                case "move-between": app.Cards.Move(card, app.List("Review").Id, 0); break;
                case "move-board": app.Cards.Move(card, app.Store.ListsOf(other!.Id)[0].Id, 0); break;
                case "duplicate": app.Cards.Duplicate(card); break;
                case "copy-to": app.Cards.CopyTo(card, app.List("Backlog").Id, 0); break;
                case "archive": app.Cards.Archive(card); break;
                case "restore": app.Cards.Restore(card); break;
                case "delete": app.Cards.Delete(card); break;
                case "comment-add": app.Cards.AddComment(card, "another"); break;
                case "comment-edit": app.Cards.EditComment(card, card.Comments[0].Id, "changed"); break;
                case "comment-delete": app.Cards.DeleteComment(card, card.Comments[0].Id); break;
                case "link-add": app.Cards.AddLink(card, "https://example.org", null); break;
                case "link-remove": app.Cards.RemoveAttachment(card, card.Attachments[0].Id); break;
                case "checklist-add": app.Cards.AddChecklist(card, "New"); break;
                case "checklist-rename": app.Cards.RenameChecklist(card, cl.Id, "Renamed"); break;
                case "checklist-delete": app.Cards.DeleteChecklist(card, cl.Id); break;
                case "checklist-duplicate": app.Cards.DuplicateChecklist(card, card.Checklists[0]); break;
                case "checklist-hide": app.Cards.ToggleHideCompleted(card, cl.Id); break;
                case "item-add": app.Cards.AddItem(card, cl.Id, "three"); break;
                case "item-edit": app.Cards.EditItem(card, cl.Id, card.Checklists[0].Items[0].Id, "uno", new DateOnly(2026, 4, 1)); break;
                case "item-toggle": app.Cards.ToggleItem(card, cl.Id, card.Checklists[0].Items[0].Id); break;
                case "item-delete": app.Cards.DeleteItem(card, cl.Id, card.Checklists[0].Items[0].Id); break;
                case "item-move": app.Cards.MoveItem(card, card.Checklists[0].Items[1].Id, cl.Id, 0); break;
                case "item-move-across": app.Cards.MoveItem(card, card.Checklists[0].Items[0].Id, card.Checklists[1].Id, 0); break;
                case "item-convert": app.Cards.ConvertItemToCard(card, cl.Id, card.Checklists[0].Items[0].Id); break;
                case "recurrence": app.Cards.SetRecurrence(card, new RecurrenceRule { Frequency = RecurrenceFrequency.Weekly, NextOccurrence = new DateOnly(2026, 3, 17) }); break;
                default: throw new InvalidOperationException(operation);
            }
        });
    }

    public static TheoryData<string> StructureOperations => new()
    {
        "list-create", "list-rename", "list-move", "list-duplicate", "list-archive", "list-restore", "list-delete",
        "list-move-board", "list-move-all", "list-archive-all", "list-sort", "list-wip",
        "board-create", "board-rename", "board-favorite", "board-duplicate", "board-archive", "board-delete", "board-move-workspace",
        "board-reorder", "label-add", "label-edit", "label-delete", "field-add", "field-edit", "field-move", "field-delete",
        "rule-add", "rule-edit", "rule-disable", "rule-delete",
        "workspace-create", "workspace-rename", "workspace-duplicate", "workspace-archive", "workspace-delete", "workspace-move",
        "template-save", "template-rename", "template-delete",
    };

    [Theory]
    [MemberData(nameof(StructureOperations))]
    public void StructureOperation_UndoesAndRedoesExactly(string operation)
    {
        var app = new TestApp();
        var c1 = app.AddCard("To Do", "Zeta");
        app.AddCard("To Do", "Alpha");
        app.Cards.ToggleLabel(app.Card(c1.Id), app.LabelId("Bug"));
        var field = app.Boards.AddField(app.CurrentBoard(), "F", CustomFieldType.Text);
        app.Boards.AddField(app.CurrentBoard(), "G", CustomFieldType.Text);
        var ws2 = app.Workspaces.Create("Second");
        var board2 = app.Boards.Create(ws2.Id, "Board 2");
        var template = app.Templates.SaveBoardAsTemplate(app.CurrentBoard(), "T", "", true);
        if (operation == "list-restore") app.Lists.Archive(app.List("Review"));
        if (operation == "board-reorder") app.Boards.Create(app.Workspace.Id, "Board 3");
        var b = app.CurrentBoard();
        var rule = b.Rules[0];

        Qa.AssertUndoRedo(app, () =>
        {
            switch (operation)
            {
                case "list-create": app.Lists.Create(b.Id, "New", 1); break;
                case "list-rename": app.Lists.Rename(app.List("To Do"), "Doing"); break;
                case "list-move": app.Lists.Move(app.List("Done"), 0); break;
                case "list-duplicate": app.Lists.Duplicate(app.List("To Do")); break;
                case "list-archive": app.Lists.Archive(app.List("To Do")); break;
                case "list-restore": app.Lists.Restore(app.Store.ListsOf(b.Id).Single(l => l.IsArchived)); break;
                case "list-delete": app.Lists.Delete(app.List("To Do")); break;
                case "list-move-board": app.Lists.MoveToBoard(app.List("To Do"), board2.Id); break;
                case "list-move-all": app.Lists.MoveAllCards(app.List("To Do"), app.List("Done").Id); break;
                case "list-archive-all": app.Lists.ArchiveAllCards(app.List("To Do")); break;
                case "list-sort": app.Lists.SortCards(app.List("To Do"), CardSort.TitleAscending); break;
                case "list-wip": app.Lists.SetWipLimit(app.List("To Do"), 4); break;
                case "board-create": app.Boards.Create(app.Workspace.Id, "New", "builtin-software"); break;
                case "board-rename": app.Boards.Rename(b, "Renamed"); break;
                case "board-favorite": app.Boards.ToggleFavorite(b); break;
                case "board-duplicate": app.Boards.Duplicate(b); break;
                case "board-archive": app.Boards.Archive(b); break;
                case "board-delete": app.Boards.Delete(b); break;
                case "board-move-workspace": app.Boards.MoveToWorkspace(b, ws2.Id); break;
                case "board-reorder": app.Boards.Reorder(b, 1); break;
                case "label-add": app.Boards.AddLabel(b, "New", "red"); break;
                case "label-edit": app.Boards.UpdateLabel(b, b.Labels[0].Id, "X", "lime"); break;
                case "label-delete": app.Boards.DeleteLabel(b, b.Labels[0].Id); break;
                case "field-add": app.Boards.AddField(b, "H", CustomFieldType.Checkbox); break;
                case "field-edit": app.Boards.UpdateField(b, field.Id, "F2", ["a"], true); break;
                case "field-move": app.Boards.MoveField(b, field.Id, 1); break;
                case "field-delete": app.Boards.DeleteField(b, field.Id); break;
                case "rule-add": app.Boards.AddRule(b, Qa.Rule(RuleTrigger.CardCompleted, RuleAction.SetDueInDays, days: 2)); break;
                case "rule-edit": app.Boards.UpdateRule(b, new AutomationRule { Id = rule.Id, Trigger = RuleTrigger.CardCompleted, Action = RuleAction.MarkIncomplete }); break;
                case "rule-disable": app.Boards.SetRuleEnabled(b, rule.Id, false); break;
                case "rule-delete": app.Boards.DeleteRule(b, rule.Id); break;
                case "workspace-create": app.Workspaces.Create("Third"); break;
                case "workspace-rename": app.Workspaces.Rename(app.Store.FindWorkspace(app.Workspace.Id)!, "Renamed"); break;
                case "workspace-duplicate": app.Workspaces.Duplicate(app.Store.FindWorkspace(app.Workspace.Id)!); break;
                case "workspace-archive": app.Workspaces.Archive(app.Store.FindWorkspace(app.Workspace.Id)!); break;
                case "workspace-delete": app.Workspaces.Delete(app.Store.FindWorkspace(app.Workspace.Id)!); break;
                case "workspace-move": app.Workspaces.Move(app.Store.FindWorkspace(ws2.Id)!, 0); break;
                case "template-save": app.Templates.SaveBoardAsTemplate(b, "T2", "", false); break;
                case "template-rename": app.Templates.Rename(template, "T renamed", "d"); break;
                case "template-delete": app.Templates.Delete(template); break;
                default: throw new InvalidOperationException(operation);
            }
        });
    }

    [Fact]
    public void Undo_OfMoveThatTriggeredAutomation_RevertsBoth()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        var before = Qa.State(app.Store);
        app.Cards.Move(card, app.List("Done").Id, 0);
        Assert.True(app.Card(card.Id).IsComplete);
        Assert.Equal("Move card", app.Store.UndoLabel);
        app.Store.Undo();
        Assert.Equal(before, Qa.State(app.Store));
        Assert.False(app.Card(card.Id).IsComplete);
        Assert.Equal(app.List("To Do").Id, app.Card(card.Id).ListId);
        app.Store.Redo();
        Assert.True(app.Card(card.Id).IsComplete);
        Assert.Equal(app.List("Done").Id, app.Card(card.Id).ListId);
    }

    [Fact]
    public void NewChange_ClearsRedo()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Rename(card, "B");
        app.Store.Undo();
        Assert.True(app.Store.CanRedo);
        Assert.Equal("Rename card", app.Store.RedoLabel);
        app.Cards.SetPriority(app.Card(card.Id), Priority.Low);
        Assert.False(app.Store.CanRedo);
        Assert.False(app.Store.Redo());
    }

    [Fact]
    public void NoOpChange_DoesNotClearRedo()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        app.Cards.Rename(card, "B");
        app.Store.Undo();
        app.Cards.SetPriority(app.Card(card.Id), Priority.None);
        Assert.True(app.Store.CanRedo);
    }

    [Fact]
    public void UndoDepth_IsLimitedBySettings()
    {
        var app = new TestApp();
        app.Store.UpdateSettings(s => s.UndoDepth = 5);
        var card = app.AddCard("To Do", "A");
        for (var i = 0; i < 10; i++) app.Cards.Rename(app.Card(card.Id), "Title " + i);
        var undone = 0;
        while (app.Store.Undo()) undone++;
        Assert.Equal(5, undone);
        Assert.Equal("Title 4", app.Card(card.Id).Title);
        Assert.False(app.Store.CanUndo);
    }

    [Fact]
    public void UndoDepth_DefaultIs50()
    {
        var app = new TestApp();
        Assert.Equal(50, app.Store.Settings.UndoDepth);
        var card = app.AddCard("To Do", "A");
        for (var i = 0; i < 60; i++) app.Cards.Rename(app.Card(card.Id), "Title " + i);
        var undone = 0;
        while (app.Store.Undo()) undone++;
        Assert.Equal(50, undone);
    }

    [Fact]
    public void Undo_WhenNothingToUndo_ReturnsFalse()
    {
        var app = new TestApp(withBoard: false);
        Assert.False(app.Store.CanUndo);
        Assert.False(app.Store.Undo());
        Assert.False(app.Store.Redo());
        Assert.Null(app.Store.UndoLabel);
    }

    [Fact]
    public void UndoRedo_ManySteps_RoundTrip()
    {
        var app = new TestApp();
        var states = new List<string> { Qa.State(app.Store) };
        var card = app.AddCard("To Do", "A");
        states.Add(Qa.State(app.Store));
        app.Cards.Move(app.Card(card.Id), app.List("Done").Id, 0);
        states.Add(Qa.State(app.Store));
        app.Cards.Rename(app.Card(card.Id), "B");
        states.Add(Qa.State(app.Store));
        app.Cards.Archive(app.Card(card.Id));
        states.Add(Qa.State(app.Store));
        for (var i = states.Count - 2; i >= 0; i--)
        {
            Assert.True(app.Store.Undo());
            Assert.Equal(states[i], Qa.State(app.Store));
        }
        for (var i = 1; i < states.Count; i++)
        {
            Assert.True(app.Store.Redo());
            Assert.Equal(states[i], Qa.State(app.Store));
        }
    }

    [Fact]
    public void ActivityIsNotRolledBackByUndo()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "A");
        var count = app.Store.ActivityOf(app.Board.Id).Count;
        app.Cards.Rename(card, "B");
        app.Store.Undo();
        Assert.Equal(count + 1, app.Store.ActivityOf(app.Board.Id).Count);
    }

    [Fact]
    public void Undo_ThenEditThroughAReferenceHeldBeforeTheUndo_IsNotLost()
    {
        // Services take entity objects. Undo/redo replace the stored objects with fresh deserialized
        // instances, so a reference the UI held from before the undo (an open card dialog, TestApp.Board)
        // becomes detached. An edit made through it must still reach the store.
        var app = new TestApp();
        var held = app.AddCard("To Do", "A");
        app.Cards.SetPriority(held, Priority.High);
        app.Store.Undo();

        app.Cards.Rename(held, "Renamed through held reference");

        Assert.Equal("Renamed through held reference", app.Card(held.Id).Title);
    }

    [Fact]
    public void Undo_ThenAddLabelThroughHeldBoardReference_IsNotLost()
    {
        var app = new TestApp();
        app.AddCard("To Do", "A"); // touches the board (NextCardNumber)
        app.Store.Undo();          // board instance in the store is replaced
        app.Boards.AddLabel(app.Board, "Urgent", "red");
        Assert.Contains(app.CurrentBoard().Labels, l => l.Name == "Urgent");
    }
}
