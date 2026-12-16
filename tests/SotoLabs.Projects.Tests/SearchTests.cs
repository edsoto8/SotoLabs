using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

public class SearchTests
{
    private static List<string> CardTitles(ProjectStore store, string query, bool includeArchived = false) =>
        SearchService.Search(store, query, includeArchived: includeArchived).Where(r => r.Kind == SearchResultKind.Card).Select(r => r.Title).ToList();

    [Fact]
    public void SnippetsShowDescriptionsAsPlainText()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        app.Cards.SetDescription(card, "## Notes\n- [ ] Open **Settings** and read the [zebra guide](https://example.com) with `code`");
        var snippet = Assert.Single(SearchService.Search(app.Store, "zebra")).Snippet;
        Assert.Equal("Notes Open Settings and read the zebra guide with code", snippet);
    }

    [Fact]
    public void FindsTitlesCaseInsensitively()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Fix the Login page");
        app.AddCard("To Do", "Other");
        Assert.Equal(["Fix the Login page"], CardTitles(app.Store, "login"));
        Assert.Equal(["Fix the Login page"], CardTitles(app.Store, "LOGIN"));
    }

    [Fact]
    public void FindsDescriptionsWithSnippet()
    {
        var app = new TestApp();
        var card = app.AddCard("To Do", "Card");
        app.Cards.SetDescription(card, "Some long text mentioning the zebra somewhere.");
        var result = Assert.Single(SearchService.Search(app.Store, "zebra"));
        Assert.Equal(SearchResultKind.Card, result.Kind);
        Assert.Contains("zebra", result.Snippet);
        Assert.Equal(app.Board.Id, result.BoardId);
        Assert.Equal("Test board › To Do", result.Context);
    }

    [Fact]
    public void FindsLabelsChecklistItemsCommentsAttachmentsAndFields()
    {
        var app = new TestApp();
        var labelled = app.AddCard("To Do", "Labelled");
        app.Cards.ToggleLabel(labelled, app.LabelId("Maintenance"));
        var checklist = app.AddCard("To Do", "Checklisted");
        var cl = app.Cards.AddChecklist(checklist, "CL");
        app.Cards.AddItem(app.Card(checklist.Id), cl.Id, "Buy pineapples");
        var commented = app.AddCard("To Do", "Commented");
        app.Cards.AddComment(commented, "Remember the walrus");
        var attached = app.AddCard("To Do", "Attached");
        app.Cards.AddLink(attached, "https://example.com/x", "Quarterly spreadsheet");
        var field = app.Boards.AddField(app.CurrentBoard(), "Sprint", CustomFieldType.Text);
        var fielded = app.AddCard("To Do", "Fielded");
        app.Cards.SetCustomField(fielded, field.Id, "Sprint Narwhal");

        Assert.Equal(["Labelled"], CardTitles(app.Store, "maintenance"));
        Assert.Equal(["Checklisted"], CardTitles(app.Store, "pineapple"));
        Assert.Equal(["Commented"], CardTitles(app.Store, "walrus"));
        Assert.Equal(["Attached"], CardTitles(app.Store, "spreadsheet"));
        Assert.Equal(["Fielded"], CardTitles(app.Store, "narwhal"));
        Assert.Equal("Checklist: Buy pineapples", SearchService.Search(app.Store, "pineapple").Single().Snippet);
        Assert.Equal("Comment: Remember the walrus", SearchService.Search(app.Store, "walrus").Single().Snippet);
        Assert.Equal("Label: Maintenance", SearchService.Search(app.Store, "maintenance").Single().Snippet);
    }

    [Fact]
    public void FindsByCardNumber()
    {
        var app = new TestApp();
        app.AddCard("To Do", "One");
        app.AddCard("To Do", "Two");
        app.AddCard("To Do", "Three");
        Assert.Equal(["Two"], CardTitles(app.Store, "#2"));
        Assert.Empty(CardTitles(app.Store, "#9"));
    }

    [Fact]
    public void MultipleTerms_AreAnded_AcrossFields()
    {
        var app = new TestApp();
        var a = app.AddCard("To Do", "Alpha report");
        app.Cards.ToggleLabel(a, app.LabelId("Bug"));
        app.AddCard("To Do", "Alpha summary");
        app.AddCard("To Do", "Beta report");
        Assert.Equal(["Alpha report"], CardTitles(app.Store, "alpha report"));
        Assert.Equal(["Alpha report"], CardTitles(app.Store, "  bug   alpha "));
        Assert.Empty(CardTitles(app.Store, "alpha gamma"));
    }

    [Fact]
    public void ArchivedItems_AreExcludedByDefault()
    {
        var app = new TestApp();
        var archivedCard = app.AddCard("To Do", "Needle card");
        app.Cards.Archive(archivedCard);
        app.AddCard("Review", "Needle in archived list");
        app.Lists.Archive(app.List("Review"));
        var otherBoard = app.Boards.Create(app.Workspace.Id, "Needle board");
        app.Cards.Create(app.Store.ListsOf(otherBoard.Id)[0].Id, "Needle on archived board");
        app.Boards.Archive(otherBoard);
        var ws = app.Workspaces.Create("Needle workspace");
        var wsBoard = app.Boards.Create(ws.Id, "Inner");
        app.Cards.Create(app.Store.ListsOf(wsBoard.Id)[0].Id, "Needle in archived workspace");
        app.Workspaces.Archive(ws);

        Assert.Empty(SearchService.Search(app.Store, "needle"));

        var all = SearchService.Search(app.Store, "needle", includeArchived: true);
        Assert.Equal(6, all.Count);
        Assert.All(all, r => Assert.True(r.IsArchived));
    }

    [Fact]
    public void FindsWorkspacesAndBoards()
    {
        var app = new TestApp();
        var ws = app.Workspaces.Create("Marketing", "Campaign planning");
        var board = app.Boards.Create(ws.Id, "Campaign Q3");
        app.Cards.Create(app.Store.ListsOf(board.Id)[0].Id, "Launch campaign");

        var results = SearchService.Search(app.Store, "campaign");
        Assert.Equal([SearchResultKind.Workspace, SearchResultKind.Board, SearchResultKind.Card], results.Select(r => r.Kind));
        Assert.Equal(ws.Id, results[0].Id);
        Assert.Equal(board.Id, results[1].Id);
        Assert.Equal("Marketing", results[1].Context);
    }

    [Fact]
    public void TitleMatchesComeFirst_ThenMostRecentlyUpdated()
    {
        var app = new TestApp();
        var desc = app.AddCard("To Do", "Something");
        app.Cards.SetDescription(desc, "about kiwis");
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        app.AddCard("To Do", "Kiwi old");
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        app.AddCard("To Do", "Kiwi new");
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        app.Cards.SetDescription(app.Card(desc.Id), "about kiwis!"); // most recently updated, but not a title match
        Assert.Equal(["Kiwi new", "Kiwi old", "Something"], CardTitles(app.Store, "kiwi"));
    }

    [Fact]
    public void EmptyQuery_ReturnsNothing_AndLimitIsRespected()
    {
        var app = new TestApp();
        for (var i = 0; i < 10; i++) app.AddCard("To Do", "Item " + i);
        Assert.Empty(SearchService.Search(app.Store, "   "));
        Assert.Equal(3, SearchService.Search(app.Store, "item", limit: 3).Count);
    }

    [Fact]
    public void Search_DoesNotChangeState()
    {
        var app = new TestApp();
        app.AddCard("To Do", "Thing");
        var state = Qa.State(app.Store);
        var revision = app.Store.Revision;
        SearchService.Search(app.Store, "thing");
        Assert.Equal(state, Qa.State(app.Store));
        Assert.Equal(revision, app.Store.Revision);
    }
}
