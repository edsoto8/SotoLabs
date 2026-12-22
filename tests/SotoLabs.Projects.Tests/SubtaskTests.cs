using SotoLabs.Projects.Core.ImportExport;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Tests;

public class SubtaskTests
{
    private static (TestApp App, TaskCard Card) Setup(params string[] titles)
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Ticket");
        if (titles.Length > 0) app.Cards.AddSubtasks(card, titles);
        return (app, app.Card(card.Id));
    }

    private static List<string> Titles(TestApp app, string cardId) => app.Card(cardId).Subtasks.Select(s => s.Title).ToList();

    [Fact]
    public void AddSubtask_TrimsTitle_StartsAsToDo_AndSkipsBlank()
    {
        var (app, card) = Setup();
        var subtask = app.Cards.AddSubtask(card, "  Write migration ");

        Assert.NotNull(subtask);
        Assert.Equal("Write migration", subtask.Title);
        Assert.Equal(SubtaskStatus.ToDo, subtask.Status);
        Assert.Equal(app.Clock.Now, subtask.CreatedAt);
        Assert.Null(app.Cards.AddSubtask(app.Card(card.Id), "   "));
        Assert.Single(app.Card(card.Id).Subtasks);
    }

    [Fact]
    public void AddSubtasks_ParsesListMarkersAndTaskBoxes_InOneUndoStep()
    {
        var (app, card) = Setup();
        var added = app.Cards.AddSubtasks(card, ["- Design", "* [x] Spec reviewed", "2. Build", "[ ] Test", "", "  ", "+ Ship"]);

        Assert.Equal(["Design", "Spec reviewed", "Build", "Test", "Ship"], added.Select(s => s.Title));
        Assert.Equal(SubtaskStatus.Done, added[1].Status);
        Assert.NotNull(added[1].CompletedAt);
        Assert.All(added.Where(s => s.Title != "Spec reviewed"), s => Assert.Equal(SubtaskStatus.ToDo, s.Status));

        app.Store.Undo();
        Assert.Empty(app.Card(card.Id).Subtasks);
    }

    [Theory]
    [InlineData("- item", "item", false)]
    [InlineData("10) item", "item", false)]
    [InlineData("- [X] item", "item", true)]
    [InlineData("-item", "-item", false)]
    [InlineData("2026 plan", "2026 plan", false)]
    [InlineData("[link](https://example.com)", "[link](https://example.com)", false)]
    public void ParseSubtaskLine_OnlyStripsRealMarkers(string line, string title, bool done)
    {
        Assert.Equal((title, done), CardService.ParseSubtaskLine(line));
    }

    [Fact]
    public void SetSubtaskStatus_TracksCompletionAndLogsActivity()
    {
        var (app, card) = Setup("Build");
        var id = card.Subtasks[0].Id;

        app.Cards.SetSubtaskStatus(card, id, SubtaskStatus.InProgress);
        Assert.Equal(SubtaskStatus.InProgress, app.Card(card.Id).Subtasks[0].Status);
        Assert.Null(app.Card(card.Id).Subtasks[0].CompletedAt);

        app.Clock.Advance(TimeSpan.FromMinutes(5));
        app.Cards.SetSubtaskStatus(app.Card(card.Id), id, SubtaskStatus.Done);
        Assert.Equal(app.Clock.Now, app.Card(card.Id).Subtasks[0].CompletedAt);

        var activity = app.Store.ActivityOfCard(app.Card(card.Id)).Where(a => a.Action == ActivityAction.SubtaskStatusChanged).ToList();
        Assert.Equal(2, activity.Count);
        Assert.Equal("Subtask “Build”: In progress → Done", ActivityText.Describe(activity[^1]));
    }

    [Fact]
    public void ToggleSubtask_SwitchesBetweenDoneAndToDo()
    {
        var (app, card) = Setup("Build");
        var id = card.Subtasks[0].Id;
        app.Cards.SetSubtaskStatus(card, id, SubtaskStatus.InProgress);

        app.Cards.ToggleSubtask(app.Card(card.Id), id);
        Assert.True(app.Card(card.Id).Subtasks[0].IsDone);

        app.Cards.ToggleSubtask(app.Card(card.Id), id);
        Assert.Equal(SubtaskStatus.ToDo, app.Card(card.Id).Subtasks[0].Status);
        Assert.Null(app.Card(card.Id).Subtasks[0].CompletedAt);
    }

    [Fact]
    public void EditSubtask_SetsTitleNotesAndDue_BlankTitleIsKept()
    {
        var (app, card) = Setup("Build");
        var id = card.Subtasks[0].Id;

        app.Cards.EditSubtask(card, id, " Build API \n", "Use the **v2** endpoint.\n\n", new DateOnly(2026, 3, 12));
        var subtask = app.Card(card.Id).Subtasks[0];
        Assert.Equal("Build API", subtask.Title);
        Assert.Equal("Use the **v2** endpoint.", subtask.Notes);
        Assert.Equal(new DateOnly(2026, 3, 12), subtask.DueDate);

        app.Cards.EditSubtask(app.Card(card.Id), id, "  ", "", null);
        subtask = app.Card(card.Id).Subtasks[0];
        Assert.Equal("Build API", subtask.Title);
        Assert.Equal("", subtask.Notes);
        Assert.Null(subtask.DueDate);
    }

    [Fact]
    public void MoveAndDeleteSubtask()
    {
        var (app, card) = Setup("a", "b", "c");
        app.Cards.MoveSubtask(card, card.Subtasks[0].Id, 2);
        Assert.Equal(["b", "c", "a"], Titles(app, card.Id));

        app.Cards.MoveSubtask(app.Card(card.Id), app.Card(card.Id).Subtasks[2].Id, 0);
        Assert.Equal(["a", "b", "c"], Titles(app, card.Id));

        app.Cards.DeleteSubtask(app.Card(card.Id), app.Card(card.Id).Subtasks[1].Id);
        Assert.Equal(["a", "c"], Titles(app, card.Id));
        app.Store.Undo();
        Assert.Equal(["a", "b", "c"], Titles(app, card.Id));
    }

    [Fact]
    public void Progress_CountsDoneSubtasks_SeparatelyFromChecklists()
    {
        var (app, card) = Setup("a", "b", "c");
        app.Cards.ToggleSubtask(card, card.Subtasks[0].Id);
        var checklist = app.Cards.AddChecklist(app.Card(card.Id), "Steps");
        app.Cards.AddItem(app.Card(card.Id), checklist.Id, "x");

        var current = app.Card(card.Id);
        Assert.Equal((1, 3), current.SubtaskProgress());
        Assert.Equal((0, 1), current.ChecklistProgress());
        Assert.True(current.HasOpenSubtasks);
    }

    [Fact]
    public void ConvertCommentToSubtasks_CreatesOnePerLineAndRemovesComment()
    {
        var (app, card) = Setup("Existing");
        var comment = app.Cards.AddComment(card, "- update schema\n- [x] write tests\n\n- deploy")!;

        var added = app.Cards.ConvertCommentToSubtasks(app.Card(card.Id), comment.Id);

        Assert.Equal(3, added.Count);
        Assert.Equal(["Existing", "update schema", "write tests", "deploy"], Titles(app, card.Id));
        Assert.True(app.Card(card.Id).Subtasks[2].IsDone);
        Assert.Empty(app.Card(card.Id).Comments);

        app.Store.Undo();
        Assert.Equal(["Existing"], Titles(app, card.Id));
        Assert.Single(app.Card(card.Id).Comments);
    }

    [Fact]
    public void ConvertCommentToSubtasks_KeepsACommentWithNoUsableLines()
    {
        var (app, card) = Setup();
        var comment = app.Cards.AddComment(card, "-  \n*")!;

        Assert.Empty(app.Cards.ConvertCommentToSubtasks(app.Card(card.Id), comment.Id));
        Assert.Single(app.Card(card.Id).Comments);
    }

    [Fact]
    public void ConvertSubtaskToCard_CreatesCardAfterSourceWithNotes()
    {
        var (app, card) = Setup("Spike caching");
        var id = card.Subtasks[0].Id;
        app.Cards.EditSubtask(card, id, "Spike caching", "Try Redis.", new DateOnly(2026, 3, 20));
        var other = app.AddCard("To Do", "Later");

        var created = app.Cards.ConvertSubtaskToCard(app.Card(card.Id), id);

        Assert.Equal(["Ticket", "Spike caching", "Later"], app.TitlesIn("To Do"));
        Assert.Equal(new DateOnly(2026, 3, 20), created.DueDate);
        Assert.StartsWith("Try Redis.", created.Description);
        Assert.Contains($"#{card.Number}", created.Description);
        Assert.Empty(app.Card(card.Id).Subtasks);
        Assert.NotEqual(other.Id, created.Id);
    }

    [Fact]
    public void DuplicateCard_CopiesSubtasksWithNewIds()
    {
        var (app, card) = Setup("a", "b");
        app.Cards.ToggleSubtask(card, card.Subtasks[1].Id);

        var copy = app.Cards.Duplicate(app.Card(card.Id));

        Assert.Equal(["a", "b"], copy.Subtasks.Select(s => s.Title));
        Assert.True(copy.Subtasks[1].IsDone);
        Assert.DoesNotContain(copy.Subtasks, s => app.Card(card.Id).Subtasks.Any(o => o.Id == s.Id));
    }

    [Fact]
    public void RecurringCopy_ResetsSubtasksToToDo()
    {
        var (app, card) = Setup("a", "b");
        app.Cards.SetSubtaskStatus(card, card.Subtasks[0].Id, SubtaskStatus.Done);
        app.Cards.SetSubtaskStatus(app.Card(card.Id), card.Subtasks[1].Id, SubtaskStatus.InProgress);
        var today = DateOnly.FromDateTime(app.Clock.Now.DateTime);
        app.Cards.SetRecurrence(app.Card(card.Id), new RecurrenceRule { Enabled = true, Frequency = RecurrenceFrequency.Daily, NextOccurrence = today });

        var created = RecurrenceService.Run(app.Store);

        var copy = Assert.Single(created);
        Assert.Equal(["a", "b"], copy.Subtasks.Select(s => s.Title));
        Assert.All(copy.Subtasks, s =>
        {
            Assert.Equal(SubtaskStatus.ToDo, s.Status);
            Assert.Null(s.CompletedAt);
        });
    }

    [Fact]
    public void Search_AndFilter_FindSubtasks()
    {
        var (app, card) = Setup("Rotate API keys");
        app.Cards.EditSubtask(card, card.Subtasks[0].Id, "Rotate API keys", "Ask ops for the vault path.", null);
        app.AddCard("To Do", "Unrelated");

        var byTitle = SearchService.Search(app.Store, "rotate");
        Assert.Equal("Subtask: Rotate API keys", Assert.Single(byTitle).Snippet);
        var byNotes = SearchService.Search(app.Store, "vault");
        Assert.Equal(card.Id, Assert.Single(byNotes).Id);

        var filter = new CardFilter { OpenSubtasks = true };
        Assert.Equal(1, filter.ActiveCount);
        var matches = app.Store.VisibleCardsOf(app.Board.Id).Where(c => filter.Matches(c, app.Board, app.Clock.Now)).ToList();
        Assert.Equal(card.Id, Assert.Single(matches).Id);

        app.Cards.ToggleSubtask(app.Card(card.Id), card.Subtasks[0].Id);
        Assert.False(filter.Matches(app.Card(card.Id), app.Board, app.Clock.Now));
    }

    [Fact]
    public void ExportImport_RoundTripsSubtasks_AndSanitizesBadValues()
    {
        var (app, card) = Setup("a", "b");
        app.Cards.SetSubtaskStatus(card, card.Subtasks[1].Id, SubtaskStatus.InProgress);
        app.Cards.EditSubtask(app.Card(card.Id), card.Subtasks[0].Id, "a", "notes", new DateOnly(2026, 4, 1));
        var json = ExportService.ExportAll(app.Store);

        var target = new TestApp(withBoard: false);
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Equal(2, preview.SubtaskCount);
        ImportService.ImportAsCopies(target.Store, preview, null);

        var imported = target.Store.Cards.Values.Single(c => c.Title == "Ticket");
        Assert.Equal(["a", "b"], imported.Subtasks.Select(s => s.Title));
        Assert.Equal("notes", imported.Subtasks[0].Notes);
        Assert.Equal(new DateOnly(2026, 4, 1), imported.Subtasks[0].DueDate);
        Assert.Equal(SubtaskStatus.InProgress, imported.Subtasks[1].Status);
        Assert.DoesNotContain(imported.Subtasks, s => app.Card(card.Id).Subtasks.Any(o => o.Id == s.Id));
    }

    [Fact]
    public void Template_KeepsSubtaskTitlesAndNotes_ButNotStatus()
    {
        var (app, card) = Setup("Plan", "Build");
        app.Cards.EditSubtask(card, card.Subtasks[0].Id, "Plan", "Write it down.", new DateOnly(2026, 4, 1));
        app.Cards.ToggleSubtask(app.Card(card.Id), card.Subtasks[1].Id);

        var template = app.Templates.SaveBoardAsTemplate(app.Board, "Tickets", "", includeCards: true);
        var board = app.Boards.Create(app.Workspace.Id, "From template", template.Id);

        var created = app.Store.CardsOf(board.Id).Single(c => c.Title == "Ticket");
        Assert.Equal(["Plan", "Build"], created.Subtasks.Select(s => s.Title));
        Assert.Equal("Write it down.", created.Subtasks[0].Notes);
        Assert.All(created.Subtasks, s =>
        {
            Assert.Equal(SubtaskStatus.ToDo, s.Status);
            Assert.Null(s.DueDate);
        });
    }
}
