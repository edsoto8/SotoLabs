using System.Globalization;
using System.Text.Json.Nodes;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>
/// Maps a Trello board JSON export (Board menu → Print, export and share → Export as JSON) to a
/// one-board snapshot. Supported and unsupported fields are listed in docs/projects/TRELLO-IMPORT.md.
/// The result is sanitized by <see cref="ImportService"/> like any other import.
/// </summary>
public static class TrelloImporter
{
    /// <summary>A Trello board export has no "format" marker but has "lists" and "cards" arrays.</summary>
    public static bool LooksLikeTrello(JsonObject root) =>
        !root.ContainsKey("format")
        && root["lists"] is JsonArray
        && root["cards"] is JsonArray
        && !root.ContainsKey("boards");

    /// <summary>Maps Trello's color names (and their _light/_dark variants) to palette keys.</summary>
    public static string MapColor(string? trelloColor, string fallback = "gray")
    {
        if (string.IsNullOrWhiteSpace(trelloColor)) return fallback;
        var color = trelloColor.Trim().ToLowerInvariant();
        if (color.StartsWith('#')) return HexColor(color) ?? fallback;
        if (color.EndsWith("_light", StringComparison.Ordinal)) color = color[..^"_light".Length];
        else if (color.EndsWith("_dark", StringComparison.Ordinal)) color = color[..^"_dark".Length];
        color = color switch
        {
            "black" or "grey" or "gray" => "gray",
            _ => color,
        };
        return Palette.OrDefault(color, fallback);
    }

    // Trello's board background colors as hex values.
    private static string? HexColor(string hex) => hex switch
    {
        "#0079bf" => "blue",
        "#d29034" => "orange",
        "#519839" => "green",
        "#b04632" => "red",
        "#89609e" => "purple",
        "#cd5a91" => "pink",
        "#4bbf6b" => "lime",
        "#00aecc" => "sky",
        "#838c91" => "gray",
        _ => null,
    };

    internal static StoreSnapshot Map(JsonObject root, TimeZoneInfo timeZone, WarningSink sink)
    {
        var data = new StoreSnapshot();
        var boardId = Str(root["id"]) ?? Ids.New();
        var prefs = root["prefs"] as JsonObject;
        var board = new Board
        {
            Id = boardId,
            Name = Str(root["name"]) ?? "Trello board",
            Description = Str(root["desc"]) ?? "",
            // "background" is a color name (or an image id); "backgroundColor" is a hex value.
            BackgroundColor = MapColor(Str(prefs?["background"]), "") is { Length: > 0 } named
                ? named
                : MapColor(Str(prefs?["backgroundColor"]), "blue"),
            IsArchived = Bool(root["closed"]) ?? false,
            CreatedAt = CreatedFromId(boardId) ?? default,
        };
        data.Boards.Add(board);

        // Labels
        foreach (var node in Arr(root["labels"]))
        {
            if (node is not JsonObject l || Str(l["id"]) is not { } id) continue;
            board.Labels.Add(new Label { Id = id, Name = Str(l["name"]) ?? "", Color = MapColor(Str(l["color"])) });
        }

        // Custom fields
        var dropdownOptions = new Dictionary<string, string>(); // option id -> text
        foreach (var node in Arr(root["customFields"]))
        {
            if (node is not JsonObject f || Str(f["id"]) is not { } id) continue;
            var type = (Str(f["type"]) ?? "text").ToLowerInvariant() switch
            {
                "number" => CustomFieldType.Number,
                "date" => CustomFieldType.Date,
                "checkbox" => CustomFieldType.Checkbox,
                "list" => CustomFieldType.Dropdown,
                _ => CustomFieldType.Text,
            };
            var field = new CustomFieldDefinition { Id = id, Name = Str(f["name"]) ?? type.ToString(), Type = type };
            foreach (var option in Arr(f["options"]).OfType<JsonObject>().OrderBy(o => Num(o["pos"]) ?? 0))
            {
                var text = Str((option["value"] as JsonObject)?["text"]);
                if (text is null) continue;
                if (Str(option["id"]) is { } optionId) dropdownOptions[optionId] = text;
                field.Options.Add(text);
            }
            board.CustomFields.Add(field);
        }

        // Lists
        var listIds = new HashSet<string>();
        var position = 0;
        foreach (var l in Arr(root["lists"]).OfType<JsonObject>().OrderBy(l => Num(l["pos"]) ?? 0))
        {
            if (Str(l["id"]) is not { } id || !listIds.Add(id)) continue;
            var closed = Bool(l["closed"]) ?? false;
            var softLimit = Num(l["softLimit"]) ?? (double.TryParse(Str(l["softLimit"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) ? s : null);
            data.Lists.Add(new BoardList
            {
                Id = id,
                BoardId = boardId,
                Name = Str(l["name"]) ?? "Untitled list",
                Position = ++position * Ordering.Step,
                IsArchived = closed,
                WipLimit = softLimit is >= 1 and <= 10_000 ? (int)softLimit : null,
                CreatedAt = CreatedFromId(id) ?? default,
            });
        }

        // Checklists, grouped by card
        var checklistsByCard = new Dictionary<string, List<(string Id, double Pos, Checklist Checklist)>>();
        foreach (var c in Arr(root["checklists"]).OfType<JsonObject>())
        {
            if (Str(c["idCard"]) is not { } cardId) continue;
            var checklist = new Checklist { Id = Str(c["id"]) ?? Ids.New(), Title = Str(c["name"]) ?? "Checklist" };
            foreach (var item in Arr(c["checkItems"]).OfType<JsonObject>().OrderBy(i => Num(i["pos"]) ?? 0))
            {
                checklist.Items.Add(new ChecklistItem
                {
                    Id = Str(item["id"]) ?? Ids.New(),
                    Text = Str(item["name"]) ?? "",
                    IsComplete = string.Equals(Str(item["state"]), "complete", StringComparison.OrdinalIgnoreCase),
                    DueDate = Instant(item["due"]) is { } due ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(due, timeZone).DateTime) : null,
                });
            }
            if (!checklistsByCard.TryGetValue(cardId, out var forCard)) checklistsByCard[cardId] = forCard = [];
            forCard.Add((checklist.Id, Num(c["pos"]) ?? 0, checklist));
        }

        // Comments (Trello keeps them as "commentCard" actions, newest first)
        var commentsByCard = new Dictionary<string, List<Comment>>();
        var actions = Arr(root["actions"]);
        foreach (var a in actions.OfType<JsonObject>())
        {
            if (Str(a["type"]) != "commentCard") continue;
            var actionData = a["data"] as JsonObject;
            if (Str((actionData?["card"] as JsonObject)?["id"]) is not { } cardId) continue;
            var text = Str(actionData?["text"]);
            if (string.IsNullOrWhiteSpace(text)) continue;
            if (!commentsByCard.TryGetValue(cardId, out var list)) commentsByCard[cardId] = list = [];
            list.Add(new Comment
            {
                Id = Str(a["id"]) ?? Ids.New(),
                Text = text,
                CreatedAt = Instant(a["date"]) ?? default,
            });
        }
        if (actions.Count >= 1000) sink.Note("Trello exports include at most the last 1000 actions, so older comments may be missing");

        // Cards
        var labelIds = board.Labels.Select(l => l.Id).ToHashSet();
        var cardIds = new HashSet<string>();
        var usedNumbers = new HashSet<int>();
        var cardsByList = Arr(root["cards"]).OfType<JsonObject>()
            .Where(c => Str(c["id"]) is { } id && Str(c["idList"]) is { } listId && listIds.Contains(listId) && cardIds.Add(id))
            .GroupBy(c => Str(c["idList"])!);
        var skippedCards = Arr(root["cards"]).Count - cardIds.Count;
        if (skippedCards > 0) sink.Note("Skipped Trello cards without a valid list", skippedCards);
        var unnumbered = new List<TaskCard>();
        var linkSkipped = 0;
        foreach (var group in cardsByList)
        {
            var cardPosition = 0;
            foreach (var c in group.OrderBy(c => Num(c["pos"]) ?? 0))
            {
                var id = Str(c["id"])!;
                var card = new TaskCard
                {
                    Id = id,
                    BoardId = boardId,
                    ListId = group.Key,
                    Title = Str(c["name"]) ?? "Untitled card",
                    Description = Str(c["desc"]) ?? "",
                    Position = ++cardPosition * Ordering.Step,
                    IsArchived = Bool(c["closed"]) ?? false,
                    IsComplete = Bool(c["dueComplete"]) ?? false,
                    CreatedAt = CreatedFromId(id) ?? default,
                    LabelIds = Arr(c["idLabels"]).Select(Str).OfType<string>().Where(labelIds.Contains).Distinct().ToList(),
                };
                if (card.IsComplete) card.CompletedAt = Instant(c["dateLastActivity"]);

                if (Instant(c["due"]) is { } due)
                {
                    var local = TimeZoneInfo.ConvertTime(due, timeZone);
                    card.DueDate = DateOnly.FromDateTime(local.DateTime);
                    card.DueTime = new TimeOnly(local.Hour, local.Minute);
                }
                if (Instant(c["start"]) is { } start)
                    card.StartDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, timeZone).DateTime);

                if ((c["cover"] as JsonObject)?["color"] is { } cover && Str(cover) is { } coverColor)
                    card.CoverColor = MapColor(coverColor, "") is { Length: > 0 } mapped ? mapped : null;

                var number = Num(c["idShort"]);
                if (number is >= 1 and <= int.MaxValue && number == Math.Floor(number.Value) && usedNumbers.Add((int)number)) card.Number = (int)number;
                else unnumbered.Add(card);

                // Checklists: in the card's idChecklists order when given, else by position.
                if (checklistsByCard.TryGetValue(id, out var checklists))
                {
                    var order = Arr(c["idChecklists"]).Select(Str).OfType<string>().ToList();
                    card.Checklists = checklists
                        .OrderBy(x => order.IndexOf(x.Id) is var i && i >= 0 ? i : int.MaxValue)
                        .ThenBy(x => x.Pos)
                        .Select(x => x.Checklist)
                        .ToList();
                }

                foreach (var attachment in Arr(c["attachments"]).OfType<JsonObject>())
                {
                    if (!Links.TryNormalize(Str(attachment["url"]), out var url) || url.Length > ImportLimits.Url)
                    {
                        linkSkipped++;
                        continue;
                    }
                    var name = Str(attachment["name"]);
                    card.Attachments.Add(new Attachment
                    {
                        Id = Str(attachment["id"]) ?? Ids.New(),
                        Kind = AttachmentKind.Link,
                        Url = url,
                        Name = string.IsNullOrWhiteSpace(name) ? Links.Describe(url) : name,
                        Size = (long)Math.Clamp(Num(attachment["bytes"]) ?? 0, 0, long.MaxValue),
                        ContentType = Str(attachment["mimeType"]) is { Length: > 0 } mime ? mime : "text/uri-list",
                        AddedAt = Instant(attachment["date"]) ?? default,
                    });
                }

                foreach (var item in Arr(c["customFieldItems"]).OfType<JsonObject>())
                {
                    if (Str(item["idCustomField"]) is not { } fieldId || board.FindField(fieldId) is not { } field) continue;
                    var value = FieldValue(field, item, dropdownOptions, timeZone);
                    if (!string.IsNullOrEmpty(value)) card.CustomFieldValues[fieldId] = value;
                }

                if (commentsByCard.TryGetValue(id, out var comments)) card.Comments = comments.OrderBy(x => x.CreatedAt).ToList();

                data.Cards.Add(card);
            }
        }
        if (linkSkipped > 0) sink.Note("Skipped Trello attachments that are not http(s) links", linkSkipped);

        var next = usedNumbers.Count == 0 ? 1 : usedNumbers.Max() + 1;
        foreach (var card in unnumbered.OrderBy(c => c.CreatedAt)) card.Number = next++;
        board.NextCardNumber = next;

        if (Arr(root["members"]).Count > 0 || Arr(root["cards"]).OfType<JsonObject>().Any(c => Arr(c["idMembers"]).Count > 0))
            sink.Note("Trello members and card assignments are not imported");
        if (Arr(root["pluginData"]).Count > 0 || Arr(root["cards"]).OfType<JsonObject>().Any(c => Arr(c["pluginData"]).Count > 0))
            sink.Note("Trello Power-Up data is not imported");
        return data;
    }

    private static string? FieldValue(CustomFieldDefinition field, JsonObject item, Dictionary<string, string> options, TimeZoneInfo timeZone)
    {
        var value = item["value"] as JsonObject;
        switch (field.Type)
        {
            case CustomFieldType.Dropdown:
                return Str(item["idValue"]) is { } optionId && options.TryGetValue(optionId, out var text) ? text : null;
            case CustomFieldType.Checkbox:
                return string.Equals(Str(value?["checked"]) ?? (Bool(value?["checked"]) is true ? "true" : null), "true", StringComparison.OrdinalIgnoreCase) ? "true" : null;
            case CustomFieldType.Number:
                var raw = Str(value?["number"]);
                if (raw is not null && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    return number.ToString("R", CultureInfo.InvariantCulture);
                return Num(value?["number"])?.ToString("R", CultureInfo.InvariantCulture);
            case CustomFieldType.Date:
                return Instant(value?["date"]) is { } date
                    ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(date, timeZone).DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : null;
            default:
                return Str(value?["text"]);
        }
    }

    /// <summary>Trello ids are Mongo ObjectIds: the first 8 hex digits are the creation time in Unix seconds.</summary>
    internal static DateTimeOffset? CreatedFromId(string? id)
    {
        if (id is null || id.Length != 24) return null;
        if (!long.TryParse(id.AsSpan(0, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var seconds)) return null;
        if (seconds <= 0) return null;
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    // ---------------------------------------------------------------- tolerant node readers

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static double? Num(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    private static bool? Bool(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static JsonArray Arr(JsonNode? node) => node as JsonArray ?? [];

    private static DateTimeOffset? Instant(JsonNode? node) =>
        Str(node) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
