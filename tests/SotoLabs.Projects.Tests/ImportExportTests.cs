using System.Text.Json.Nodes;
using SotoLabs.Projects.Core.ImportExport;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Tests;

/// <summary>Builds a board that uses every feature an export must preserve.</summary>
internal static class SampleData
{
    public static TestApp RichApp()
    {
        var app = new TestApp();
        var board = app.Board;
        var points = app.Boards.AddField(board, "Points", CustomFieldType.Number, showOnCard: true);
        var env = app.Boards.AddField(board, "Env", CustomFieldType.Dropdown, ["Prod", "Staging"]);
        var flag = app.Boards.AddField(board, "Flag", CustomFieldType.Checkbox);
        var bug = board.Labels.First(l => l.Name == "Bug");
        var feature = board.Labels.First(l => l.Name == "Feature");
        app.Boards.AddRule(board, new AutomationRule
        {
            Trigger = RuleTrigger.CardEntersList,
            TriggerListId = app.List("Review").Id,
            Action = RuleAction.AddLabel,
            ActionLabelId = feature.Id,
        });

        var card = app.Cards.Create(app.List("To Do").Id, "Fix login");
        app.Cards.SetDescription(card, "Users **cannot** log in.\n\n- step 1\n- step 2");
        app.Cards.ToggleLabel(card, bug.Id);
        app.Cards.ToggleLabel(card, feature.Id);
        app.Cards.SetPriority(card, Priority.High);
        app.Cards.SetDates(card, new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 20), new TimeOnly(14, 30));
        var checklist = app.Cards.AddChecklist(card, "Steps");
        var item1 = app.Cards.AddItem(card, checklist.Id, "Reproduce")!;
        app.Cards.AddItem(card, checklist.Id, "Fix");
        app.Cards.ToggleItem(card, checklist.Id, item1.Id);
        app.Cards.AddComment(card, "Seen on Safari too.");
        app.Cards.AddLink(card, "https://github.com/acme/app/issues/12", null);
        app.Cards.AddAttachment(card, new Attachment { Kind = AttachmentKind.File, Name = "log.txt", FileId = "file-123", Size = 42, ContentType = "text/plain" });
        app.Cards.SetCustomField(card, points.Id, "5");
        app.Cards.SetCustomField(card, env.Id, "Prod");
        app.Cards.SetCustomField(card, flag.Id, "true");
        app.Cards.SetCover(card, "red");

        var recurring = app.Cards.Create(app.List("Backlog").Id, "Weekly review");
        app.Cards.SetRecurrence(recurring, new RecurrenceRule
        {
            Frequency = RecurrenceFrequency.Weekly,
            NextOccurrence = new DateOnly(2026, 3, 16),
            TargetListId = app.List("To Do").Id,
        });

        var done = app.Cards.Create(app.List("In Progress").Id, "Ship it");
        app.Cards.Move(done, app.List("Done").Id, 0); // automation marks it complete

        var archived = app.Cards.Create(app.List("Backlog").Id, "Old idea");
        app.Cards.Archive(archived);

        var oldList = app.Lists.Create(board.Id, "Parking lot");
        app.Cards.Create(oldList.Id, "Parked card");
        app.Lists.Archive(oldList);

        app.Store.UpdateSettings(s => s.UndoDepth = 77);
        app.Templates.SaveBoardAsTemplate(board, "My template", "Saved", includeCards: true);
        return app;
    }

    /// <summary>A comparable description of a board: lists, cards and everything on them, by names (not ids).</summary>
    public static List<string> Describe(ProjectStore store, Board board)
    {
        var lines = new List<string>
        {
            $"board {board.Name} | {board.Description} | {board.BackgroundColor} | next {board.NextCardNumber}",
            "labels " + string.Join(",", board.Labels.Select(l => $"{l.Name}:{l.Color}")),
            "fields " + string.Join(",", board.CustomFields.Select(f => $"{f.Name}:{f.Type}:{string.Join("/", f.Options)}:{f.ShowOnCard}")),
        };
        lines.AddRange(board.Rules.Select(r => "rule " + r.Enabled + " " + BoardService.Describe(board, r, store)));
        foreach (var list in store.ListsOf(board.Id))
        {
            lines.Add($"list {list.Name} archived={list.IsArchived} wip={list.WipLimit}");
            foreach (var c in store.CardsIn(list.Id))
            {
                lines.Add($"  card #{c.Number} {c.Title} | {c.Description} | {c.Priority} | {c.StartDate} | {c.DueDate} {c.DueTime} | complete={c.IsComplete} {c.CompletedAt} | archived={c.IsArchived} | cover={c.CoverColor} | created={c.CreatedAt:O}");
                lines.Add("    labels " + string.Join(",", c.LabelIds.Select(id => board.FindLabel(id)!.Name)));
                lines.Add("    fields " + string.Join(",", c.CustomFieldValues.OrderBy(kv => board.FindField(kv.Key)!.Name).Select(kv => $"{board.FindField(kv.Key)!.Name}={kv.Value}")));
                foreach (var checklist in c.Checklists)
                    lines.Add($"    checklist {checklist.Title}: " + string.Join(",", checklist.Items.Select(i => $"{i.Text}:{i.IsComplete}:{i.DueDate}")));
                foreach (var comment in c.Comments) lines.Add($"    comment {comment.Text} {comment.CreatedAt:O}");
                foreach (var a in c.Attachments) lines.Add($"    attachment {a.Kind} {a.Name} {a.Url} {a.FileId} {a.Size} {a.ContentType}");
                if (c.Recurrence is { } r)
                    lines.Add($"    recurrence {r.Frequency} {r.Interval} {r.NextOccurrence} → {store.FindList(r.TargetListId)?.Name}");
            }
        }
        lines.Add("activity " + string.Join(",", store.ActivityOf(board.Id).Select(a => $"{a.Action}:{a.Entity}")));
        return lines;
    }

    public static Dictionary<(EntityKind, string), string> SerializeAll(ProjectStore store)
    {
        var result = new Dictionary<(EntityKind, string), string>();
        foreach (var w in store.Workspaces.Values) result[(EntityKind.Workspace, w.Id)] = ProjectJson.Serialize(w);
        foreach (var b in store.Boards.Values) result[(EntityKind.Board, b.Id)] = ProjectJson.Serialize(b);
        foreach (var l in store.Lists.Values) result[(EntityKind.List, l.Id)] = ProjectJson.Serialize(l);
        foreach (var c in store.Cards.Values) result[(EntityKind.Card, c.Id)] = ProjectJson.Serialize(c);
        foreach (var t in store.Templates.Values) result[(EntityKind.Template, t.Id)] = ProjectJson.Serialize(t);
        return result;
    }

    /// <summary>Every id in the store, including nested ones (labels, fields, rules, checklists, items, attachments, comments).</summary>
    public static HashSet<string> AllIds(ProjectStore store)
    {
        var ids = new HashSet<string>();
        ids.UnionWith(store.Workspaces.Keys);
        ids.UnionWith(store.Lists.Keys);
        foreach (var b in store.Boards.Values)
        {
            ids.Add(b.Id);
            ids.UnionWith(b.Labels.Select(l => l.Id));
            ids.UnionWith(b.CustomFields.Select(f => f.Id));
            ids.UnionWith(b.Rules.Select(r => r.Id));
        }
        foreach (var c in store.Cards.Values)
        {
            ids.Add(c.Id);
            ids.UnionWith(c.Checklists.Select(x => x.Id));
            ids.UnionWith(c.Checklists.SelectMany(x => x.Items).Select(i => i.Id));
            ids.UnionWith(c.Attachments.Select(a => a.Id));
            ids.UnionWith(c.Comments.Select(a => a.Id));
        }
        return ids;
    }
}

public class ImportExportTests
{
    // ---------------------------------------------------------------- export format

    [Fact]
    public void ExportBoard_WritesFormatHeaderAndOnlyThatBoard()
    {
        var app = SampleData.RichApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other board");
        app.Cards.Create(app.Store.ActiveListsOf(other.Id)[0].Id, "Not exported");

        var json = ExportService.ExportBoard(app.Store, app.Board.Id);
        var root = JsonNode.Parse(json)!.AsObject();

        Assert.Equal("sotolabs-projects", (string?)root["format"]);
        Assert.Equal(1, (int?)root["schemaVersion"]);
        Assert.Equal("board", (string?)root["scope"]);
        Assert.NotNull(root["exportedAt"]);
        Assert.Single(root["boards"]!.AsArray());
        Assert.Empty(root["workspaces"]!.AsArray());
        Assert.Empty(root["templates"]!.AsArray());
        Assert.Null(root["settings"]);
        Assert.DoesNotContain("Not exported", json);
        Assert.All(root["activity"]!.AsArray(), a => Assert.Equal(app.Board.Id, (string?)a!["boardId"]));
        // Archived records are included (an export is a backup).
        Assert.Contains("Old idea", json);
        Assert.Contains("Parked card", json);
        // Enums are strings, names camelCase.
        Assert.Contains("\"priority\": \"High\"", json);
    }

    [Fact]
    public void ExportAll_IncludesEverything()
    {
        var app = SampleData.RichApp();
        var second = app.Workspaces.Create("Second");
        app.Boards.Create(second.Id, "B2");

        var preview = ImportService.Preview(ExportService.ExportAll(app.Store), TimeZoneInfo.Utc);

        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Equal(ExportScope.All, preview.Scope);
        Assert.Equal(2, preview.WorkspaceCount);
        Assert.Equal(2, preview.BoardCount);
        Assert.Equal(app.Store.Cards.Count, preview.CardCount);
        Assert.Equal(1, preview.Counts.Templates);
        Assert.Equal(77, preview.Snapshot!.Settings.UndoDepth);
        Assert.Equal(app.Store.ToSnapshot().Activity.Count, preview.Counts.Activity);
        Assert.Equal(["file-123"], preview.FileIds);
        Assert.True(preview.CanReplaceAll);
    }

    [Fact]
    public void ExportWorkspace_IncludesItsBoardsOnly()
    {
        var app = SampleData.RichApp();
        var archivedBoard = app.Boards.Create(app.Workspace.Id, "Archived board");
        app.Boards.Archive(archivedBoard);
        var other = app.Workspaces.Create("Other");
        app.Boards.Create(other.Id, "Elsewhere");

        var preview = ImportService.Preview(ExportService.ExportWorkspace(app.Store, app.Workspace.Id), TimeZoneInfo.Utc);

        Assert.True(preview.IsValid);
        Assert.Equal(ExportScope.Workspace, preview.Scope);
        Assert.Equal(1, preview.WorkspaceCount);
        Assert.Equal(["Archived board", "Test board"], preview.BoardNames.Order());
        Assert.False(preview.RequiresTargetWorkspace);
        Assert.False(preview.CanReplaceAll);
    }

    [Fact]
    public void Export_UnknownIds_Throw()
    {
        var app = new TestApp();
        Assert.Throws<ArgumentException>(() => ExportService.ExportBoard(app.Store, "nope"));
        Assert.Throws<ArgumentException>(() => ExportService.ExportWorkspace(app.Store, "nope"));
    }

    // ---------------------------------------------------------------- round trips

    [Fact]
    public void BoardRoundTrip_IntoAnotherStore_PreservesEverything()
    {
        var source = SampleData.RichApp();
        var json = ExportService.ExportBoard(source.Store, source.Board.Id);

        var target = new TestApp(withBoard: false);
        var workspace = target.Workspaces.Create("Imports");
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        Assert.Empty(preview.Warnings);
        Assert.True(preview.RequiresTargetWorkspace);

        var result = ImportService.ImportAsCopies(target.Store, preview, workspace.Id);

        var imported = target.Store.FindBoard(Assert.Single(result.BoardIds))!;
        Assert.Equal(workspace.Id, imported.WorkspaceId);
        Assert.NotEqual(source.Board.Id, imported.Id);
        Assert.Equal(SampleData.Describe(source.Store, source.Board), SampleData.Describe(target.Store, imported));
        Assert.Equal(source.Store.ActivityOf(source.Board.Id).Count, target.Store.ActivityOf(imported.Id).Count);
        Assert.Equal("file-123", Assert.Single(result.FileIds).Value);
        Assert.Equal(5, result.Counts.Cards); // archived cards included
    }

    [Fact]
    public void ImportedAutomationRulesKeepWorking()
    {
        var source = SampleData.RichApp();
        var target = new TestApp();
        var preview = ImportService.Preview(ExportService.ExportBoard(source.Store, source.Board.Id), TimeZoneInfo.Utc);
        var board = target.Store.FindBoard(ImportService.ImportAsCopies(target.Store, preview, target.Workspace.Id).BoardIds[0])!;

        var lists = target.Store.ActiveListsOf(board.Id);
        var card = target.Cards.Create(lists.First(l => l.Name == "To Do").Id, "New");
        target.Cards.Move(card, lists.First(l => l.Name == "Review").Id, 0);
        Assert.Contains(board.Labels.First(l => l.Name == "Feature").Id, card.LabelIds);
        target.Cards.Move(card, lists.First(l => l.Name == "Done").Id, 0);
        Assert.True(card.IsComplete);

        var recurring = target.Store.CardsOf(board.Id).First(c => c.Title == "Weekly review");
        Assert.Equal(lists.First(l => l.Name == "To Do").Id, recurring.Recurrence!.TargetListId);
    }

    [Fact]
    public void ImportOwnExportIntoItself_CreatesFreshIdsAndChangesNothing()
    {
        var app = SampleData.RichApp();
        var before = SampleData.SerializeAll(app.Store);
        var idsBefore = SampleData.AllIds(app.Store);
        var activityBefore = app.Store.ActivityOf(app.Board.Id).Count;
        var json = ExportService.ExportBoard(app.Store, app.Board.Id);

        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        var first = ImportService.ImportAsCopies(app.Store, preview, app.Workspace.Id);
        var second = ImportService.ImportAsCopies(app.Store, preview, app.Workspace.Id); // the same preview twice

        foreach (var (key, value) in before) Assert.Equal(value, SampleData.SerializeAll(app.Store)[key]);
        Assert.Equal(activityBefore, app.Store.ActivityOf(app.Board.Id).Count);

        Assert.Equal(3, app.Store.BoardsIn(app.Workspace.Id).Count);
        Assert.NotEqual(first.BoardIds[0], second.BoardIds[0]);
        var copy = app.Store.FindBoard(first.BoardIds[0])!;
        Assert.Equal(SampleData.Describe(app.Store, app.Board).Skip(1), SampleData.Describe(app.Store, copy).Skip(1));
        Assert.DoesNotContain(copy.Labels, l => idsBefore.Contains(l.Id));
        Assert.All(app.Store.CardsOf(copy.Id), c =>
        {
            Assert.DoesNotContain(c.Id, idsBefore);
            Assert.All(c.Checklists, x => Assert.DoesNotContain(x.Id, idsBefore));
            Assert.All(c.Checklists.SelectMany(x => x.Items), i => Assert.DoesNotContain(i.Id, idsBefore));
            Assert.All(c.LabelIds, id => Assert.Contains(copy.Labels, l => l.Id == id));
        });
        Assert.All(copy.Rules, r => Assert.DoesNotContain(r.Id, idsBefore));
    }

    [Fact]
    public void ImportAsCopies_IsOneUndoStep()
    {
        var app = SampleData.RichApp();
        var boards = app.Store.Boards.Count;
        var cards = app.Store.Cards.Count;
        var preview = ImportService.Preview(ExportService.ExportBoard(app.Store, app.Board.Id), TimeZoneInfo.Utc);
        ImportService.ImportAsCopies(app.Store, preview, app.Workspace.Id);
        Assert.Equal("Import", app.Store.UndoLabel);
        Assert.True(app.Store.Undo());
        Assert.Equal(boards, app.Store.Boards.Count);
        Assert.Equal(cards, app.Store.Cards.Count);
    }

    [Fact]
    public void WorkspaceAndFullImportsCreateNewWorkspaces()
    {
        var app = SampleData.RichApp();
        var workspaces = app.Store.Workspaces.Count;
        var templates = app.Store.Templates.Count;

        var all = ImportService.Preview(ExportService.ExportAll(app.Store), TimeZoneInfo.Utc);
        var result = ImportService.ImportAsCopies(app.Store, all, null);

        Assert.Equal(workspaces * 2, app.Store.Workspaces.Count);
        Assert.Equal(templates * 2, app.Store.Templates.Count);
        var newWorkspace = app.Store.FindWorkspace(Assert.Single(result.WorkspaceIds))!;
        Assert.Equal("Test workspace", newWorkspace.Name);
        var copy = Assert.Single(app.Store.BoardsIn(newWorkspace.Id));
        Assert.Equal(SampleData.Describe(app.Store, app.Board).Skip(1), SampleData.Describe(app.Store, copy).Skip(1));
        Assert.Equal(77, app.Store.Settings.UndoDepth); // settings are not touched by copy imports

        var template = app.Store.FindTemplate(Assert.Single(result.TemplateIds))!;
        Assert.Equal("My template", template.Name);
        Assert.All(template.Cards.SelectMany(c => c.LabelIds), id => Assert.Contains(template.Labels, l => l.Id == id));
    }

    [Fact]
    public void BoardImport_RequiresAnExistingTargetWorkspace()
    {
        var app = SampleData.RichApp();
        var preview = ImportService.Preview(ExportService.ExportBoard(app.Store, app.Board.Id), TimeZoneInfo.Utc);
        Assert.Throws<ArgumentException>(() => ImportService.ImportAsCopies(app.Store, preview, null));
        Assert.Throws<ArgumentException>(() => ImportService.ImportAsCopies(app.Store, preview, "missing"));
    }

    [Fact]
    public void InvalidPreview_CannotBeImported()
    {
        var app = new TestApp();
        var preview = ImportService.Preview("{", TimeZoneInfo.Utc);
        Assert.Throws<InvalidOperationException>(() => ImportService.ImportAsCopies(app.Store, preview, app.Workspace.Id));
        Assert.Throws<InvalidOperationException>(() => ImportService.ReplaceAll(app.Store, preview));
    }

    // ---------------------------------------------------------------- replace all

    [Fact]
    public void ReplaceAll_RestoresAFullBackup()
    {
        var source = SampleData.RichApp();
        var json = ExportService.ExportAll(source.Store);

        var target = new TestApp();
        target.Cards.Create(target.List("To Do").Id, "Will be gone");
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        ImportService.ReplaceAll(target.Store, preview);

        Assert.Equal(source.Store.Boards.Keys.Order(), target.Store.Boards.Keys.Order());
        Assert.Equal(source.Store.Cards.Keys.Order(), target.Store.Cards.Keys.Order());
        Assert.Equal(source.Store.Templates.Keys, target.Store.Templates.Keys);
        Assert.DoesNotContain(target.Store.Cards.Values, c => c.Title == "Will be gone");
        Assert.Equal(77, target.Store.Settings.UndoDepth);
        var board = target.Store.FindBoard(source.Board.Id)!;
        Assert.Equal(SampleData.Describe(source.Store, source.Board), SampleData.Describe(target.Store, board));
        Assert.True(target.Store.ReplacedAll);
        // The old records are queued for deletion from storage.
        var batch = target.Store.TakeDirty();
        Assert.Contains(batch.Deletes, d => d.Kind == EntityKind.Board && d.Id == target.Board.Id);
    }

    [Fact]
    public void ReplaceAll_RejectsBoardExports()
    {
        var app = SampleData.RichApp();
        var preview = ImportService.Preview(ExportService.ExportBoard(app.Store, app.Board.Id), TimeZoneInfo.Utc);
        Assert.True(preview.IsValid);
        Assert.False(preview.CanReplaceAll);
        Assert.Throws<InvalidOperationException>(() => ImportService.ReplaceAll(app.Store, preview));
    }

    // ---------------------------------------------------------------- bad input

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("{\"format\":\"something-else\"}")]
    [InlineData("{\"format\":12}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"schemaVersion\":99,\"scope\":\"board\"}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"schemaVersion\":\"one\"}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"scope\":\"board\",\"boards\":\"nope\"}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"scope\":\"board\",\"boards\":[1,\"x\",null,[]]}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"scope\":\"all\"}")]
    [InlineData("{\"format\":\"sotolabs-projects\",\"scope\":\"board\",\"boards\":[{\"id\":\"a\",\"name\":\"x\"}],}")] // trailing comma is fine
    public void Preview_NeverThrows(string? json)
    {
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        Assert.NotNull(preview);
        if (!preview.IsValid) Assert.NotEmpty(preview.Errors);
    }

    [Fact]
    public void Preview_ReportsSpecificErrors()
    {
        Assert.Contains("not valid JSON", Assert.Single(ImportService.Preview("{\"a\":", TimeZoneInfo.Utc).Errors));
        Assert.Contains("newer version", Assert.Single(ImportService.Preview("{\"format\":\"sotolabs-projects\",\"schemaVersion\":2}", TimeZoneInfo.Utc).Errors));
        var unknown = ImportService.Preview("{\"hello\":\"world\"}", TimeZoneInfo.Utc);
        Assert.Equal(ImportFormat.Unknown, unknown.Format);
        Assert.Contains("not a SotoLabs Projects export or a Trello", Assert.Single(unknown.Errors));
        Assert.Contains("no boards", Assert.Single(ImportService.Preview("{\"format\":\"sotolabs-projects\",\"scope\":\"board\"}", TimeZoneInfo.Utc).Errors));
    }

    [Fact]
    public void Preview_DeeplyNestedJson_IsAnError()
    {
        var json = "{\"format\":\"sotolabs-projects\",\"x\":" + new string('[', 5000) + new string(']', 5000) + "}";
        var preview = ImportService.Preview(json, TimeZoneInfo.Utc);
        Assert.False(preview.IsValid);
        Assert.NotEmpty(preview.Errors);
    }

    [Fact]
    public void Preview_IgnoresUnknownPropertiesLikeFiles()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportAll(app.Store))!.AsObject();
        root["files"] = new JsonArray(new JsonObject { ["id"] = "file-123", ["data"] = "aGVsbG8=" });
        root["cards"]![0]!["someFutureField"] = 5;
        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);
        Assert.True(preview.IsValid);
        Assert.Empty(preview.Warnings);
    }

    [Fact]
    public void Preview_MissingSchemaVersion_IsTreatedAsVersionOne()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportBoard(app.Store, app.Board.Id))!.AsObject();
        root.Remove("schemaVersion");
        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);
        Assert.True(preview.IsValid);
        Assert.Equal(1, preview.SchemaVersion);
    }

    [Fact]
    public void Preview_MissingScope_IsNeverTreatedAsFullBackup()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportAll(app.Store))!.AsObject();
        root.Remove("scope");
        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);
        Assert.True(preview.IsValid);
        Assert.Equal(ExportScope.Workspace, preview.Scope);
        Assert.False(preview.CanReplaceAll);
        Assert.NotEmpty(preview.Warnings);
    }

    [Fact]
    public void Preview_WrongTypedValues_AreRepairedOrSkipped()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportBoard(app.Store, app.Board.Id))!.AsObject();
        var cards = root["cards"]!.AsArray();
        var card = cards.First(c => (string?)c!["title"] == "Fix login")!.AsObject();
        card["priority"] = "Bogus";           // unknown enum name
        card["description"] = 12345;          // wrong type
        card["labelIds"] = "not-a-list";      // wrong type
        card["checklists"]![0]!["items"]![0]!["isComplete"] = "maybe";
        cards.Add(42);                        // not an object
        cards.Add(new JsonObject { ["id"] = "x", ["createdAt"] = new JsonArray() }); // board/list missing → dropped

        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);

        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        var fixedCard = preview.Snapshot!.Cards.First(c => c.Title == "Fix login");
        Assert.Equal(Priority.None, fixedCard.Priority);
        Assert.Equal("", fixedCard.Description);
        Assert.Empty(fixedCard.LabelIds);
        Assert.False(fixedCard.Checklists[0].Items[0].IsComplete);
        Assert.Equal("Reproduce", fixedCard.Checklists[0].Items[0].Text);
        Assert.Equal(5, preview.CardCount);
        Assert.Contains(preview.Warnings, w => w.Contains("Ignored invalid values in card"));
        Assert.Contains(preview.Warnings, w => w.Contains("not objects"));
        Assert.Contains(preview.Warnings, w => w.Contains("list is missing") || w.Contains("board is missing"));
    }

    // ---------------------------------------------------------------- sanitization

    [Fact]
    public void Sanitize_DropsUnsafeLinksDefaultsColorsAndDanglingReferences()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportBoard(app.Store, app.Board.Id))!.AsObject();
        var board = root["boards"]![0]!.AsObject();
        board["backgroundColor"] = "#ff00ff";
        board["labels"]![0]!["color"] = "chartreuse";
        var card = root["cards"]!.AsArray().First(c => (string?)c!["title"] == "Fix login")!.AsObject();
        card["attachments"]!.AsArray().Add(new JsonObject { ["id"] = "evil", ["kind"] = "Link", ["name"] = "click", ["url"] = "javascript:alert(1)" });
        card["attachments"]!.AsArray().Add(new JsonObject { ["id"] = "data", ["kind"] = "Link", ["url"] = "data:text/html,<script>alert(1)</script>" });
        card["attachments"]!.AsArray().Add(new JsonObject { ["id"] = "nofile", ["kind"] = "File", ["name"] = "x" });
        card["labelIds"]!.AsArray().Add("no-such-label");
        card["customFieldValues"]!["no-such-field"] = "1";
        card["coverColor"] = "url(evil)";
        card["priority"] = 99;
        card["title"] = new string('t', 100_000);
        card["description"] = new string('d', 200_000);
        root["cards"]!.AsArray().Add(new JsonObject { ["id"] = "orphan", ["boardId"] = (string?)board["id"], ["listId"] = "gone", ["title"] = "Orphan" });
        root["lists"]!.AsArray().Add(new JsonObject { ["id"] = "orphan-list", ["boardId"] = "other-board", ["name"] = "X" });
        root["activity"]!.AsArray().Add(new JsonObject { ["id"] = "a1", ["boardId"] = "other-board", ["action"] = "CardCreated" });
        board["rules"]!.AsArray().Add(new JsonObject { ["trigger"] = "CardEntersList", ["triggerListId"] = "gone", ["action"] = "MarkComplete" });

        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);

        Assert.True(preview.IsValid, string.Join("; ", preview.Errors));
        var data = preview.Snapshot!;
        var b = data.Boards[0];
        Assert.Equal("blue", b.BackgroundColor);
        Assert.Equal("blue", b.Labels[0].Color);
        var c = data.Cards.First(x => x.Title.StartsWith('t'));
        Assert.DoesNotContain(c.Attachments, a => a.Id is "evil" or "data" or "nofile");
        Assert.All(c.Attachments.Where(a => a.Kind == AttachmentKind.Link), a => Assert.StartsWith("https://", a.Url));
        Assert.DoesNotContain("no-such-label", c.LabelIds);
        Assert.False(c.CustomFieldValues.ContainsKey("no-such-field"));
        Assert.Null(c.CoverColor);
        Assert.Equal(Priority.None, c.Priority);
        Assert.Equal(ImportLimits.Name, c.Title.Length);
        Assert.Equal(ImportLimits.Description, c.Description.Length);
        Assert.DoesNotContain(data.Cards, x => x.Id == "orphan");
        Assert.DoesNotContain(data.Lists, x => x.Id == "orphan-list");
        Assert.DoesNotContain(data.Activity, x => x.Id == "a1");
        Assert.Equal(app.Board.Rules.Count, b.Rules.Count);
        Assert.Contains(preview.Warnings, w => w.Contains("unsafe or invalid URL") && w.Contains("2×"));
        Assert.Contains(preview.Warnings, w => w.Contains("refer to missing lists"));
    }

    [Fact]
    public void Sanitize_FileAttachmentsKeepTheirFileId()
    {
        var app = SampleData.RichApp();
        var preview = ImportService.Preview(ExportService.ExportBoard(app.Store, app.Board.Id), TimeZoneInfo.Utc);
        var attachment = preview.Snapshot!.Cards.SelectMany(c => c.Attachments).Single(a => a.Kind == AttachmentKind.File);
        Assert.Equal("file-123", attachment.FileId);
        Assert.Null(attachment.Url);
    }

    [Fact]
    public void Sanitize_DuplicateIdsAreDropped()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportBoard(app.Store, app.Board.Id))!.AsObject();
        var cards = root["cards"]!.AsArray();
        cards.Add(cards[0]!.DeepClone());
        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);
        Assert.Equal(5, preview.CardCount);
        Assert.Contains(preview.Warnings, w => w.Contains("duplicate cards"));
    }

    [Fact]
    public void Sanitize_BoardsWithoutWorkspace_GoToRecoveredWorkspace()
    {
        var app = SampleData.RichApp();
        var root = JsonNode.Parse(ExportService.ExportWorkspace(app.Store, app.Workspace.Id))!.AsObject();
        root["boards"]![0]!["workspaceId"] = "gone";
        var preview = ImportService.Preview(root.ToJsonString(), TimeZoneInfo.Utc);
        Assert.True(preview.IsValid);
        Assert.Equal(2, preview.WorkspaceCount);
        Assert.Contains(preview.Snapshot!.Workspaces, w => w.Name == "Recovered boards");
        var result = ImportService.ImportAsCopies(app.Store, preview, null);
        Assert.Equal(2, result.WorkspaceIds.Count);
    }

    [Fact]
    public void ReferencedFileIds_ByScope()
    {
        var app = SampleData.RichApp();
        var other = app.Boards.Create(app.Workspace.Id, "Other");
        app.Boards.Update(other, b => b.BackgroundImageFileId = "bg-1");
        var elsewhere = app.Workspaces.Create("Elsewhere");
        var far = app.Boards.Create(elsewhere.Id, "Far");
        var card = app.Cards.Create(app.Store.ActiveListsOf(far.Id)[0].Id, "With file");
        app.Cards.AddAttachment(card, new Attachment { Kind = AttachmentKind.File, Name = "a.png", FileId = "file-far" });
        app.Cards.AddLink(card, "https://example.com", null);

        Assert.Equal(["file-123"], ExportService.ReferencedFileIds(app.Store, boardId: app.Board.Id));
        Assert.Equal(["bg-1", "file-123"], ExportService.ReferencedFileIds(app.Store, workspaceId: app.Workspace.Id).Order());
        Assert.Equal(["bg-1", "file-123", "file-far"], ExportService.ReferencedFileIds(app.Store).Order());
        Assert.Empty(ExportService.ReferencedFileIds(app.Store, boardId: "missing"));
    }
}
