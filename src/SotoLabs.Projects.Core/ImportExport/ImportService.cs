using System.Text.Json;
using System.Text.Json.Nodes;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>
/// Reads SotoLabs exports and Trello board exports, validates and sanitizes them, and imports them
/// either as copies (fresh ids, existing data untouched) or as a full replace (backup restore).
/// </summary>
public static class ImportService
{
    /// <summary>Files larger than this (in UTF-16 chars) are rejected before parsing.</summary>
    public const int MaxJsonChars = 256 * 1024 * 1024;

    /// <summary>Reads and validates an import file. Never throws; problems are reported in the preview.</summary>
    public static ImportPreview Preview(string? json) => Preview(json, TimeZoneInfo.Local, DataMigrator.Default);

    /// <summary>
    /// As <see cref="Preview(string)"/>, converting Trello's UTC due instants to dates and times in
    /// <paramref name="timeZone"/> (the user's zone).
    /// </summary>
    public static ImportPreview Preview(string? json, TimeZoneInfo timeZone) => Preview(json, timeZone, DataMigrator.Default);

    internal static ImportPreview Preview(string? json, TimeZoneInfo timeZone, DataMigrator migrator)
    {
        var preview = new ImportPreview();
        var sink = new WarningSink();
        try
        {
            Read(json, timeZone, migrator, preview, sink);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            preview.Snapshot = null;
            preview.Errors.Add($"The file could not be read: {ex.Message}");
        }
        sink.CopyTo(preview.Warnings);
        if (preview.Snapshot is { } data)
        {
            preview.Counts = ImportCounts.Of(data);
            preview.BoardNames = data.Boards.Select(b => b.Name).ToList();
            preview.FileIds = ReferencedFileIds(data);
        }
        return preview;
    }

    private static void Read(string? json, TimeZoneInfo timeZone, DataMigrator migrator, ImportPreview preview, WarningSink sink)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            preview.Errors.Add("The file is empty.");
            return;
        }
        if (json.Length > MaxJsonChars)
        {
            preview.Errors.Add("The file is too large to import.");
            return;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, documentOptions: LenientJson.DocumentOptions);
        }
        catch (JsonException ex)
        {
            var where = ex.LineNumber is { } line ? $" (line {line + 1})" : "";
            preview.Errors.Add($"The file is not valid JSON{where}.");
            return;
        }

        if (node is not JsonObject root)
        {
            preview.Errors.Add("This is not a SotoLabs Projects export or a Trello board export.");
            return;
        }

        if (root.TryGetPropertyValue("format", out var formatNode))
        {
            var format = formatNode is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            if (format != ExportDocument.FormatName)
            {
                preview.Errors.Add(format is null
                    ? "The file's \"format\" is not recognized."
                    : $"Unsupported file format \"{Truncate(format, 60)}\".");
                return;
            }
            preview.Format = ImportFormat.SotoLabs;
            ReadSotoLabs(root, migrator, preview, sink);
        }
        else if (TrelloImporter.LooksLikeTrello(root))
        {
            preview.Format = ImportFormat.Trello;
            preview.Scope = ExportScope.Board;
            var data = TrelloImporter.Map(root, timeZone, sink);
            Sanitizer.Sanitize(data, ExportScope.Board, sink);
            preview.Snapshot = data;
            if (data.Boards.Count == 0) preview.Errors.Add("The Trello file contains no board.");
        }
        else
        {
            preview.Errors.Add("This is not a SotoLabs Projects export or a Trello board export.");
        }
    }

    private static void ReadSotoLabs(JsonObject root, DataMigrator migrator, ImportPreview preview, WarningSink sink)
    {
        var migration = migrator.Migrate(root);
        preview.SchemaVersion = migration.OriginalVersion;
        if (!migration.Succeeded)
        {
            preview.Errors.Add(migration.Error ?? "The file could not be upgraded.");
            return;
        }
        root = migration.Document!;

        var scopeName = root["scope"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? s : null;
        var scope = ExportDocument.ParseScope(scopeName);

        if (root["exportedAt"] is JsonValue ev && ev.TryGetValue<DateTimeOffset>(out var exportedAt)) preview.ExportedAt = exportedAt;

        var context = ImportExportJsonContext.Default;
        var data = new StoreSnapshot
        {
            Workspaces = LenientJson.ReadArray(root, "workspaces", context.Workspace, "workspace", sink),
            Boards = LenientJson.ReadArray(root, "boards", context.Board, "board", sink),
            Lists = LenientJson.ReadArray(root, "lists", context.BoardList, "list", sink),
            Cards = LenientJson.ReadArray(root, "cards", context.TaskCard, "card", sink),
            Activity = LenientJson.ReadArray(root, "activity", context.ActivityEntry, "activity", sink),
            Templates = LenientJson.ReadArray(root, "templates", context.BoardTemplate, "template", sink),
            Settings = root["settings"] is JsonObject ? LenientJson.Read(root["settings"], context.AppSettings, "settings", sink) ?? new() : new(),
        };

        if (scope is null)
        {
            // Never infer "all": replacing everything must be asked for explicitly by the file.
            scope = data.Workspaces.Count > 0 ? ExportScope.Workspace : ExportScope.Board;
            sink.Note($"The file does not say what it contains; it is treated as a {ExportDocument.ScopeName(scope.Value)} export");
        }
        preview.Scope = scope.Value;
        if (scope == ExportScope.Board && data.Workspaces.Count > 0)
        {
            data.Workspaces.Clear(); // a board export is imported into a workspace the user picks
        }
        if (scope != ExportScope.All)
        {
            if (data.Templates.Count > 0) sink.Note("Templates are only imported from full backups and were ignored");
            data.Templates.Clear();
        }

        Sanitizer.Sanitize(data, scope.Value, sink);
        preview.Snapshot = data;

        if (scope != ExportScope.All && data.Boards.Count == 0)
            preview.Errors.Add("The file contains no boards.");
        else if (scope == ExportScope.All && data.Workspaces.Count == 0 && data.Boards.Count == 0 && data.Templates.Count == 0)
            preview.Errors.Add("The file contains nothing to import.");
    }

    // ---------------------------------------------------------------- import as copies

    /// <summary>
    /// Imports the previewed data as new records with fresh ids (references remapped). Existing data is
    /// never changed. Board exports and Trello boards go into <paramref name="targetWorkspaceId"/>
    /// (required for them); workspace and full exports create new workspaces. One undo step.
    /// </summary>
    public static ImportResult ImportAsCopies(ProjectStore store, ImportPreview preview, string? targetWorkspaceId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(preview);
        if (!preview.IsValid) throw new InvalidOperationException("The file has errors and cannot be imported.");
        if (preview.RequiresTargetWorkspace)
        {
            if (string.IsNullOrEmpty(targetWorkspaceId))
                throw new ArgumentException("Choose a workspace to import the board into.", nameof(targetWorkspaceId));
            if (store.FindWorkspace(targetWorkspaceId) is null)
                throw new ArgumentException("Unknown workspace.", nameof(targetWorkspaceId));
        }
        var data = Clone(preview.Snapshot!);
        var target = preview.RequiresTargetWorkspace ? targetWorkspaceId : null;
        var includeTemplates = preview.Format == ImportFormat.SotoLabs && preview.Scope == ExportScope.All;
        return store.Mutate("Import", scope => Copy(scope, data, target, includeTemplates));
    }

    private static ImportResult Copy(ChangeScope scope, StoreSnapshot data, string? targetWorkspaceId, bool includeTemplates)
    {
        var store = scope.Store;
        var workspaceMap = new Dictionary<string, string>();
        var boardMap = new Dictionary<string, string>();
        var listMap = new Dictionary<string, string>();
        var cardMap = new Dictionary<string, string>();
        var labelMaps = new Dictionary<string, Dictionary<string, string>>();
        var fieldMaps = new Dictionary<string, Dictionary<string, string>>();
        var ruleMaps = new Dictionary<string, Dictionary<string, string>>();
        var workspaceIds = new List<string>();
        var boardIds = new List<string>();
        var templateIds = new List<string>();

        if (targetWorkspaceId is null)
        {
            foreach (var workspace in data.Workspaces.OrderBy(w => w.Position).ThenBy(w => w.CreatedAt))
            {
                var id = Ids.New();
                workspaceMap[workspace.Id] = id;
                workspace.Id = id;
                workspace.Position = Ordering.After(store.Workspaces.Values.Select(w => w.Position));
                scope.Add(workspace);
                workspaceIds.Add(id);
            }
        }

        var oldBoardOf = new Dictionary<string, string>(); // new board id -> old board id
        foreach (var board in data.Boards.OrderBy(b => b.Position).ThenBy(b => b.CreatedAt))
        {
            var oldId = board.Id;
            var id = Ids.New();
            boardMap[oldId] = id;
            oldBoardOf[id] = oldId;
            board.Id = id;
            if (targetWorkspaceId is not null)
            {
                board.WorkspaceId = targetWorkspaceId;
                board.Position = Ordering.After(store.BoardsIn(targetWorkspaceId).Select(b => b.Position));
            }
            else
            {
                board.WorkspaceId = workspaceMap[board.WorkspaceId];
            }
            var labels = labelMaps[oldId] = [];
            foreach (var label in board.Labels) label.Id = labels[label.Id] = Ids.New();
            var fields = fieldMaps[oldId] = [];
            foreach (var field in board.CustomFields) field.Id = fields[field.Id] = Ids.New();
        }

        foreach (var list in data.Lists)
        {
            var id = Ids.New();
            listMap[list.Id] = id;
            list.Id = id;
            list.BoardId = boardMap[list.BoardId];
            scope.Add(list);
        }

        foreach (var board in data.Boards)
        {
            var oldId = oldBoardOf[board.Id];
            var rules = ruleMaps[oldId] = [];
            foreach (var rule in board.Rules)
            {
                rule.Id = rules[rule.Id] = Ids.New();
                rule.TriggerListId = Map(listMap, rule.TriggerListId);
                rule.ActionListId = Map(listMap, rule.ActionListId);
                rule.ActionLabelId = Map(labelMaps[oldId], rule.ActionLabelId);
            }
            scope.Add(board);
            boardIds.Add(board.Id);
        }

        foreach (var card in data.Cards) cardMap[card.Id] = Ids.New();
        foreach (var card in data.Cards)
        {
            var oldBoardId = card.BoardId;
            card.Id = cardMap[card.Id];
            card.BoardId = boardMap[oldBoardId];
            card.ListId = listMap[card.ListId];
            var labels = labelMaps[oldBoardId];
            card.LabelIds = card.LabelIds.Select(l => Map(labels, l)).OfType<string>().ToList();
            var fields = fieldMaps[oldBoardId];
            card.CustomFieldValues = card.CustomFieldValues
                .Where(kv => fields.ContainsKey(kv.Key))
                .ToDictionary(kv => fields[kv.Key], kv => kv.Value);
            var rules = ruleMaps[oldBoardId];
            card.AutomationMarks = card.AutomationMarks.Select(m => Map(rules, m)).OfType<string>().ToList();
            card.RecurrenceSourceId = Map(cardMap, card.RecurrenceSourceId);
            if (card.RecurrenceSourceId is null) card.OccurrenceDate = null;
            if (card.Recurrence is { } recurrence) recurrence.TargetListId = Map(listMap, recurrence.TargetListId);
            foreach (var subtask in card.Subtasks) subtask.Id = Ids.New();
            foreach (var checklist in card.Checklists)
            {
                checklist.Id = Ids.New();
                foreach (var item in checklist.Items) item.Id = Ids.New();
            }
            foreach (var attachment in card.Attachments) attachment.Id = Ids.New();
            foreach (var comment in card.Comments) comment.Id = Ids.New();
            scope.Add(card);
        }

        foreach (var entry in data.Activity.OrderBy(a => a.Timestamp))
        {
            entry.Id = Ids.New();
            entry.BoardId = boardMap[entry.BoardId];
            entry.CardId = Map(cardMap, entry.CardId);
            scope.Activity.Add(entry);
        }

        if (includeTemplates)
        {
            foreach (var template in data.Templates)
            {
                template.Id = Ids.New();
                var labels = new Dictionary<string, string>();
                foreach (var label in template.Labels) label.Id = labels[label.Id] = Ids.New();
                foreach (var field in template.CustomFields) field.Id = Ids.New();
                foreach (var rule in template.Rules)
                {
                    rule.Id = Ids.New();
                    rule.ActionLabelId = Map(labels, rule.ActionLabelId);
                }
                foreach (var card in template.Cards)
                {
                    card.LabelIds = card.LabelIds.Select(l => Map(labels, l)).OfType<string>().ToList();
                    foreach (var subtask in card.Subtasks) subtask.Id = Ids.New();
                    foreach (var checklist in card.Checklists)
                    {
                        checklist.Id = Ids.New();
                        foreach (var item in checklist.Items) item.Id = Ids.New();
                    }
                }
                scope.Add(template);
                templateIds.Add(template.Id);
            }
        }
        else
        {
            data.Templates.Clear();
        }
        data.Workspaces.RemoveAll(w => !workspaceIds.Contains(w.Id));

        return new ImportResult
        {
            WorkspaceIds = workspaceIds,
            BoardIds = boardIds,
            TemplateIds = templateIds,
            Counts = ImportCounts.Of(data),
            FileIds = ReferencedFileIds(data).ToDictionary(id => id, id => id),
        };
    }

    // ---------------------------------------------------------------- replace all

    /// <summary>
    /// Restores a full backup: replaces ALL data in the store with the file's data (not undoable). Only
    /// for SotoLabs exports with scope "all".
    /// </summary>
    public static void ReplaceAll(ProjectStore store, ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(preview);
        if (!preview.IsValid) throw new InvalidOperationException("The file has errors and cannot be restored.");
        if (!preview.CanReplaceAll) throw new InvalidOperationException("Only a full SotoLabs Projects backup can replace all data.");
        store.ReplaceAll(Clone(preview.Snapshot!));
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Distinct file ids referenced by file attachments and board background images.</summary>
    public static IReadOnlyList<string> ReferencedFileIds(StoreSnapshot data)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>();
        foreach (var board in data.Boards)
        {
            if (board.BackgroundImageFileId is { } bg && seen.Add(bg)) ids.Add(bg);
        }
        foreach (var card in data.Cards)
        {
            foreach (var attachment in card.Attachments)
            {
                if (attachment.Kind == AttachmentKind.File && attachment.FileId is { } id && seen.Add(id)) ids.Add(id);
            }
        }
        return ids;
    }

    private static StoreSnapshot Clone(StoreSnapshot snapshot)
    {
        var info = ImportExportJsonContext.Default.StoreSnapshot;
        return JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(snapshot, info), info)!;
    }

    private static string? Map(Dictionary<string, string> map, string? id) =>
        id is not null && map.TryGetValue(id, out var mapped) ? mapped : null;

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
