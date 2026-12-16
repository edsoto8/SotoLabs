using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class TemplateTests
{
    public static TheoryData<string, string[]> BuiltIns => new()
    {
        { "builtin-basic", ["Backlog", "To Do", "In Progress", "Review", "Done"] },
        { "builtin-software", ["Backlog", "Ready for Development", "In Development", "Code Review", "QA Testing", "Ready for Release", "Done"] },
        { "builtin-personal", ["Inbox", "Today", "This Week", "Upcoming", "Done"] },
        { "builtin-project", ["Planning", "Not Started", "In Progress", "Blocked", "Review", "Completed"] },
        { "builtin-learning", ["Topics to Learn", "Currently Learning", "Practice", "Review", "Mastered"] },
        { "builtin-weekly", ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Weekend"] },
        { "builtin-bugs", ["Reported", "Triaged", "Investigating", "In Progress", "Testing", "Resolved"] },
    };

    [Theory]
    [MemberData(nameof(BuiltIns))]
    public void Create_FromBuiltInTemplate_HasTemplateListsLabelsAndRules(string templateId, string[] lists)
    {
        var app = new TestApp();
        var template = TemplateService.Find(app.Store, templateId)!;
        var templateJson = ProjectJson.Serialize(template);

        var board = app.Boards.Create(app.Workspace.Id, "From " + templateId, templateId);

        var boardLists = app.Store.ListsOf(board.Id);
        Assert.Equal(lists, boardLists.Select(l => l.Name));
        Assert.Equal(8, board.Labels.Count);
        Assert.Equal(template.CustomFields.Select(f => f.Name), board.CustomFields.Select(f => f.Name));
        Assert.DoesNotContain(board.Labels, l => template.Labels.Any(t => t.Id == l.Id));
        Assert.DoesNotContain(board.CustomFields, f => template.CustomFields.Any(t => t.Id == f.Id));
        if (templateId == "builtin-weekly")
        {
            Assert.Empty(board.Rules);
        }
        else
        {
            Assert.Equal(2, board.Rules.Count);
            Assert.All(board.Rules, r => Assert.Equal(boardLists[^1].Id, r.TriggerListId));
        }
        Assert.Equal(templateJson, ProjectJson.Serialize(template)); // template not modified by use
    }

    [Fact]
    public void All_ListsSevenBuiltInsThenCustomTemplates()
    {
        var app = new TestApp();
        Assert.Equal(7, app.Templates.All().Count);
        app.Templates.SaveBoardAsTemplate(app.Board, "Mine", "", includeCards: false);
        Assert.Equal(8, app.Templates.All().Count);
        Assert.Equal("Mine", app.Templates.All()[^1].Name);
    }

    [Fact]
    public void ModifyingCreatedBoard_DoesNotModifyTemplate()
    {
        var app = new TestApp();
        var template = TemplateService.Find(app.Store, Defaults.BasicTemplateId)!;
        var before = ProjectJson.Serialize(template);
        app.Boards.UpdateLabel(app.Board, app.Board.Labels[0].Id, "Changed", "lime");
        app.Boards.AddLabel(app.CurrentBoard(), "Extra", "red");
        app.Boards.DeleteRule(app.CurrentBoard(), app.CurrentBoard().Rules[0].Id);
        Assert.Equal(before, ProjectJson.Serialize(template));
    }

    [Fact]
    public void SaveBoardAsTemplate_ThenCreate_ReproducesBoard()
    {
        var app = new TestApp();
        var board = app.CurrentBoard();
        var field = app.Boards.AddField(board, "Points", CustomFieldType.Number);
        app.Boards.AddRule(app.CurrentBoard(), Qa.Rule(RuleTrigger.CardEntersList, RuleAction.AddLabel, app.List("Review").Id, label: app.LabelId("Testing")));
        app.Lists.Archive(app.List("Backlog"));
        var card = app.AddCard("To Do", "Template card");
        app.Cards.ToggleLabel(card, app.LabelId("Bug"));
        app.Cards.SetPriority(app.Card(card.Id), Priority.High);
        var cl = app.Cards.AddChecklist(app.Card(card.Id), "Steps");
        var item = app.Cards.AddItem(app.Card(card.Id), cl.Id, "Step 1")!;
        app.Cards.ToggleItem(app.Card(card.Id), cl.Id, item.Id);

        var template = app.Templates.SaveBoardAsTemplate(app.CurrentBoard(), "My template", " desc ", includeCards: true);
        Assert.False(template.IsBuiltIn);
        Assert.Equal(["To Do", "In Progress", "Review", "Done"], template.Lists);
        Assert.Equal("desc", template.Description);
        Assert.Same(template, app.Store.FindTemplate(template.Id));
        var templateJson = ProjectJson.Serialize(template);

        var created = app.Boards.Create(app.Workspace.Id, "Created", template.Id);
        var lists = app.Store.ListsOf(created.Id);
        Assert.Equal(["To Do", "In Progress", "Review", "Done"], lists.Select(l => l.Name));
        Assert.Equal("desc", created.Description);
        Assert.Equal(["Points"], created.CustomFields.Select(f => f.Name));
        Assert.NotEqual(field.Id, created.CustomFields[0].Id);

        Assert.Equal(3, created.Rules.Count);
        var labelRule = created.Rules.Single(r => r.Action == RuleAction.AddLabel);
        Assert.Equal(lists.Single(l => l.Name == "Review").Id, labelRule.TriggerListId);
        Assert.Equal("Testing", created.FindLabel(labelRule.ActionLabelId!)?.Name);
        Assert.All(created.Rules.Where(r => r.Action != RuleAction.AddLabel), r => Assert.Equal(lists[^1].Id, r.TriggerListId));

        var newCard = Assert.Single(app.Store.CardsOf(created.Id));
        Assert.Equal("Template card", newCard.Title);
        Assert.Equal(lists[0].Id, newCard.ListId);
        Assert.Equal(Priority.High, newCard.Priority);
        Assert.Equal(1, newCard.Number);
        Assert.Equal(2, created.NextCardNumber);
        Assert.Equal("Bug", created.FindLabel(Assert.Single(newCard.LabelIds))?.Name);
        var newItem = Assert.Single(Assert.Single(newCard.Checklists).Items);
        Assert.Equal("Step 1", newItem.Text);
        Assert.False(newItem.IsComplete);

        // Using the template again does not modify it and produces fresh ids.
        var again = app.Boards.Create(app.Workspace.Id, "Again", template.Id);
        Assert.Equal(templateJson, ProjectJson.Serialize(app.Store.FindTemplate(template.Id)!));
        Assert.Empty(app.Store.ListsOf(again.Id).Select(l => l.Id).Intersect(lists.Select(l => l.Id)));
        Assert.NotEqual(newCard.Id, app.Store.CardsOf(again.Id).Single().Id);
    }

    [Fact]
    public void Create_FromTemplate_WithoutCards()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Card");
        var template = app.Templates.SaveBoardAsTemplate(app.Board, "", "", includeCards: true);
        Assert.Equal("Test board template", template.Name);
        var board = app.Boards.Create(app.Workspace.Id, "Empty", template.Id, includeTemplateCards: false);
        Assert.Empty(app.Store.CardsOf(board.Id));
    }

    [Fact]
    public void RenameAndDelete_CustomTemplate_BuiltInsAreProtected()
    {
        var app = new TestApp();
        var template = app.Templates.SaveBoardAsTemplate(app.Board, "T", "", false);
        app.Templates.Rename(template, "Renamed", "New desc");
        Assert.Equal("Renamed", app.Store.FindTemplate(template.Id)!.Name);
        app.Templates.Delete(app.Store.FindTemplate(template.Id)!);
        Assert.Null(app.Store.FindTemplate(template.Id));

        var builtIn = TemplateService.Find(app.Store, Defaults.BasicTemplateId)!;
        app.Templates.Rename(builtIn, "Hacked", "");
        app.Templates.Delete(builtIn);
        Assert.Equal("Basic Kanban", TemplateService.Find(app.Store, Defaults.BasicTemplateId)!.Name);
    }

    [Fact]
    public void SaveBoardAsTemplate_IsUndoable()
    {
        var app = new TestApp();
        Qa.AssertUndoRedo(app, () => app.Templates.SaveBoardAsTemplate(app.Board, "T", "", true));
    }
}
