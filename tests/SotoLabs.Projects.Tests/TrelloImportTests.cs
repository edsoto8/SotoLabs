using SotoLabs.Projects.Core.ImportExport;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Tests;

public class TrelloImportTests
{
    // A trimmed but realistic Trello board export (ids are Mongo ObjectIds; 0x65f1a000 = 2024-03-13T12:45:52Z).
    private const string Sample = """
    {
      "id": "65f1a000aaaaaaaaaaaaaaaa",
      "name": "Website relaunch",
      "desc": "Everything for the **new** site.",
      "closed": false,
      "idOrganization": "5f0000000000000000000000",
      "shortUrl": "https://trello.com/b/AbCdEf12",
      "prefs": { "background": "green", "backgroundColor": "#519839", "permissionLevel": "private" },
      "labelNames": { "green": "Design", "red": "Bug" },
      "labels": [
        { "id": "lab-green", "idBoard": "65f1a000aaaaaaaaaaaaaaaa", "name": "Design", "color": "green" },
        { "id": "lab-red", "name": "Bug", "color": "red_dark" },
        { "id": "lab-black", "name": "Blocked", "color": "black_light" },
        { "id": "lab-none", "name": "No color", "color": null },
        { "id": "lab-weird", "name": "Weird", "color": "magenta" }
      ],
      "lists": [
        { "id": "list-done", "name": "Done", "closed": false, "pos": 49152 },
        { "id": "list-todo", "name": "To Do", "closed": false, "pos": 16384, "softLimit": "3" },
        { "id": "list-doing", "name": "Doing", "closed": false, "pos": 32768 },
        { "id": "list-old", "name": "Old stuff", "closed": true, "pos": 65536 }
      ],
      "customFields": [
        { "id": "cf-points", "name": "Points", "type": "number" },
        { "id": "cf-owner", "name": "Owner", "type": "text" },
        { "id": "cf-launch", "name": "Launch", "type": "date" },
        { "id": "cf-approved", "name": "Approved", "type": "checkbox" },
        { "id": "cf-env", "name": "Env", "type": "list",
          "options": [ { "id": "opt-staging", "value": { "text": "Staging" }, "pos": 2 },
                       { "id": "opt-prod", "value": { "text": "Prod" }, "pos": 1 } ] }
      ],
      "cards": [
        {
          "id": "65f1a100bbbbbbbbbbbbbbbb", "idShort": 7, "name": "Design homepage", "desc": "Hero + nav",
          "idList": "list-todo", "closed": false, "pos": 2000,
          "due": "2026-03-15T22:30:00.000Z", "start": "2026-03-10T23:30:00.000Z", "dueComplete": false,
          "idLabels": ["lab-green", "lab-red", "lab-missing"],
          "idChecklists": ["cl-2", "cl-1"],
          "idMembers": ["m1"],
          "cover": { "color": "sky" },
          "attachments": [
            { "id": "att-1", "name": "Mockup", "url": "https://www.figma.com/file/abc", "bytes": null, "mimeType": "", "date": "2026-03-01T10:00:00.000Z" },
            { "id": "att-2", "name": "logo.png", "url": "https://trello.com/1/cards/x/attachments/y/download/logo.png", "bytes": 2048, "mimeType": "image/png", "date": "2026-03-02T10:00:00.000Z", "isUpload": true },
            { "id": "att-3", "name": "bad", "url": "javascript:alert(1)" }
          ],
          "customFieldItems": [
            { "idCustomField": "cf-points", "value": { "number": "8" } },
            { "idCustomField": "cf-owner", "value": { "text": "Ana" } },
            { "idCustomField": "cf-launch", "value": { "date": "2026-04-01T22:00:00.000Z" } },
            { "idCustomField": "cf-approved", "value": { "checked": "true" } },
            { "idCustomField": "cf-env", "idValue": "opt-prod" },
            { "idCustomField": "cf-unknown", "value": { "text": "x" } }
          ]
        },
        {
          "id": "65f1a200cccccccccccccccc", "idShort": 3, "name": "Write copy", "desc": "",
          "idList": "list-todo", "closed": false, "pos": 1000, "due": null, "dueComplete": false, "idLabels": []
        },
        {
          "id": "65f1a300dddddddddddddddd", "name": "Pick fonts", "idList": "list-done", "closed": false, "pos": 1,
          "due": "2026-03-01T09:00:00.000Z", "dueComplete": true, "dateLastActivity": "2026-03-02T08:00:00.000Z"
        },
        { "id": "65f1a400eeeeeeeeeeeeeeee", "idShort": 9, "name": "Archived card", "idList": "list-doing", "closed": true, "pos": 5 },
        { "id": "65f1a500ffffffffffffffff", "idShort": 10, "name": "In closed list", "idList": "list-old", "closed": false, "pos": 5 },
        { "id": "orphan", "name": "No list", "idList": "list-gone" }
      ],
      "checklists": [
        { "id": "cl-1", "name": "Assets", "idCard": "65f1a100bbbbbbbbbbbbbbbb", "pos": 100,
          "checkItems": [ { "id": "ci-2", "name": "Icons", "state": "incomplete", "pos": 2 },
                          { "id": "ci-1", "name": "Photos", "state": "complete", "pos": 1, "due": "2026-03-12T23:00:00.000Z" } ] },
        { "id": "cl-2", "name": "Review", "idCard": "65f1a100bbbbbbbbbbbbbbbb", "pos": 200,
          "checkItems": [ { "id": "ci-3", "name": "Sign-off", "state": "incomplete", "pos": 1 } ] }
      ],
      "actions": [
        { "id": "act-2", "type": "commentCard", "date": "2026-03-05T12:00:00.000Z",
          "data": { "text": "Second comment", "card": { "id": "65f1a100bbbbbbbbbbbbbbbb", "name": "Design homepage" } } },
        { "id": "act-1", "type": "commentCard", "date": "2026-03-04T12:00:00.000Z",
          "data": { "text": "First comment", "card": { "id": "65f1a100bbbbbbbbbbbbbbbb" } } },
        { "id": "act-3", "type": "updateCard", "date": "2026-03-04T12:00:00.000Z", "data": { "card": { "id": "65f1a100bbbbbbbbbbbbbbbb" } } }
      ],
      "members": [ { "id": "m1", "fullName": "Ana" } ]
    }
    """;

    private static readonly TimeZoneInfo PlusTwo = TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test+2", "Test+2");

    [Fact]
    public void Preview_DetectsTrelloAndCounts()
    {
        var preview = ImportService.Preview(Sample, PlusTwo);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Equal(ImportFormat.Trello, preview.Format);
        Assert.True(preview.RequiresTargetWorkspace);
        Assert.False(preview.CanReplaceAll);
        Assert.Equal(["Website relaunch"], preview.BoardNames);
        Assert.Equal(4, preview.ListCount);
        Assert.Equal(5, preview.CardCount);
        Assert.Equal(2, preview.ChecklistCount);
        Assert.Equal(2, preview.CommentCount);
        Assert.Equal(2, preview.AttachmentCount);
        Assert.Equal(5, preview.LabelCount);
        Assert.Contains(preview.Warnings, w => w.Contains("not http(s) links"));
        Assert.Contains(preview.Warnings, w => w.Contains("without a valid list"));
        Assert.Contains(preview.Warnings, w => w.Contains("members"));
    }

    [Fact]
    public void Import_MapsBoardListsCardsAndFields()
    {
        var app = new TestApp();
        var preview = ImportService.Preview(Sample, PlusTwo);
        var result = ImportService.ImportAsCopies(app.Store, preview, app.Workspace.Id);
        var board = app.Store.FindBoard(Assert.Single(result.BoardIds))!;

        Assert.Equal("Website relaunch", board.Name);
        Assert.Equal("Everything for the **new** site.", board.Description);
        Assert.Equal("green", board.BackgroundColor);
        Assert.Equal(app.Workspace.Id, board.WorkspaceId);

        Assert.Equal(["Design:green", "Bug:red", "Blocked:gray", "No color:gray", "Weird:gray"],
            board.Labels.Select(l => $"{l.Name}:{l.Color}"));

        var lists = app.Store.ListsOf(board.Id);
        Assert.Equal(["To Do", "Doing", "Done", "Old stuff"], lists.Select(l => l.Name));
        Assert.True(lists[3].IsArchived);
        Assert.Equal(3, lists[0].WipLimit);

        Assert.Equal(["Write copy", "Design homepage"], app.Store.CardsIn(lists[0].Id).Select(c => c.Title));
        var card = app.Store.CardsIn(lists[0].Id)[1];
        Assert.Equal(7, card.Number);
        Assert.Equal("Hero + nav", card.Description);
        Assert.Equal(["Design", "Bug"], card.LabelIds.Select(id => board.FindLabel(id)!.Name));
        Assert.Equal("sky", card.CoverColor);
        // 22:30Z on the 15th is 00:30 on the 16th at UTC+2.
        Assert.Equal(new DateOnly(2026, 3, 16), card.DueDate);
        Assert.Equal(new TimeOnly(0, 30), card.DueTime);
        Assert.Equal(new DateOnly(2026, 3, 11), card.StartDate);
        Assert.False(card.IsComplete);
        Assert.Equal(new DateTimeOffset(2024, 3, 13, 12, 50, 8, TimeSpan.Zero), card.CreatedAt);

        Assert.Equal(["Review", "Assets"], card.Checklists.Select(c => c.Title));
        Assert.Equal(["Photos:True:2026-03-13", "Icons:False:"],
            card.Checklists[1].Items.Select(i => $"{i.Text}:{i.IsComplete}:{i.DueDate?.ToString("yyyy-MM-dd")}"));

        Assert.Equal(["First comment", "Second comment"], card.Comments.Select(c => c.Text));

        Assert.Equal(2, card.Attachments.Count);
        Assert.All(card.Attachments, a => Assert.Equal(AttachmentKind.Link, a.Kind));
        Assert.Equal("https://www.figma.com/file/abc", card.Attachments[0].Url);
        Assert.Equal("text/uri-list", card.Attachments[0].ContentType);
        Assert.Equal(2048, card.Attachments[1].Size);
        Assert.Equal("image/png", card.Attachments[1].ContentType);

        string Field(string name) => card.CustomFieldValues[board.CustomFields.First(f => f.Name == name).Id];
        Assert.Equal(5, board.CustomFields.Count);
        Assert.Equal(CustomFieldType.Dropdown, board.CustomFields.First(f => f.Name == "Env").Type);
        Assert.Equal(["Prod", "Staging"], board.CustomFields.First(f => f.Name == "Env").Options);
        Assert.Equal("8", Field("Points"));
        Assert.Equal("Ana", Field("Owner"));
        Assert.Equal("2026-04-02", Field("Launch"));
        Assert.Equal("true", Field("Approved"));
        Assert.Equal("Prod", Field("Env"));
        Assert.Equal(5, card.CustomFieldValues.Count);

        var done = Assert.Single(app.Store.CardsIn(lists[2].Id));
        Assert.True(done.IsComplete);
        Assert.Equal(new DateTimeOffset(2026, 3, 2, 8, 0, 0, TimeSpan.Zero), done.CompletedAt);
        Assert.Equal(new TimeOnly(11, 0), done.DueTime);
        Assert.Equal(11, done.Number); // no idShort: numbered after the highest one

        Assert.True(Assert.Single(app.Store.CardsIn(lists[1].Id)).IsArchived);
        Assert.Equal(12, board.NextCardNumber);
    }

    [Fact]
    public void Import_RequiresTargetWorkspace()
    {
        var app = new TestApp();
        var preview = ImportService.Preview(Sample, PlusTwo);
        Assert.Throws<ArgumentException>(() => ImportService.ImportAsCopies(app.Store, preview, null));
    }

    [Fact]
    public void MinimalTrelloFile_Imports()
    {
        var preview = ImportService.Preview("""{"name":"Tiny","lists":[{"id":"l","name":"A"}],"cards":[{"id":"c","name":"x","idList":"l"}]}""", TimeZoneInfo.Utc);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Equal(1, preview.CardCount);
        Assert.Equal("blue", preview.Snapshot!.Boards[0].BackgroundColor);
    }

    [Fact]
    public void TrelloFileWithWrongTypes_DoesNotThrow()
    {
        var preview = ImportService.Preview("""{"name":5,"lists":[1,{"id":3},{"id":"l","name":[],"pos":"x"}],"cards":[{"id":"c","idList":"l","due":"garbage","idLabels":"x","attachments":{},"customFieldItems":[1]}],"labels":"x","checklists":[{"idCard":"c","checkItems":"no"}],"actions":[{"type":"commentCard","data":5}]}""", TimeZoneInfo.Utc);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        var card = Assert.Single(preview.Snapshot!.Cards);
        Assert.Null(card.DueDate);
        Assert.Equal("Untitled card", card.Title);
        Assert.Equal("Trello board", preview.Snapshot.Boards[0].Name);
    }

    [Theory]
    [InlineData("green", "green")]
    [InlineData("green_light", "green")]
    [InlineData("purple_dark", "purple")]
    [InlineData("black", "gray")]
    [InlineData("black_dark", "gray")]
    [InlineData("grey", "gray")]
    [InlineData("sky_light", "sky")]
    [InlineData("lime", "lime")]
    [InlineData("pink", "pink")]
    [InlineData("#0079BF", "blue")]
    [InlineData(null, "gray")]
    [InlineData("rainbow", "gray")]
    public void MapColor(string? trello, string expected) => Assert.Equal(expected, TrelloImporter.MapColor(trello));
}
