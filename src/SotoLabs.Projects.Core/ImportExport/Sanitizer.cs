using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>Length caps applied to imported text.</summary>
public static class ImportLimits
{
    public const int Name = 500;
    public const int Description = 50_000;
    public const int Comment = 50_000;
    public const int Icon = 16;
    public const int Url = 4096;
    public const int Id = 128;
    public const int FileId = 256;
    public const int ContentType = 255;
    public const int FieldValue = 5_000;
    public const int FieldOptions = 200;
    public const int ActivityText = 2_000;
}

/// <summary>
/// Makes parsed import data safe and consistent before anything touches the store: caps string lengths,
/// replaces null strings and collections, validates palette colors, enums and links, and drops dangling
/// references. Works in place on a snapshot that the importer owns.
/// </summary>
internal static class Sanitizer
{
    public static void Sanitize(StoreSnapshot data, ExportScope scope, WarningSink sink)
    {
        data.Workspaces = (data.Workspaces ?? []).Where(w => w is not null).ToList();
        data.Boards = (data.Boards ?? []).Where(b => b is not null).ToList();
        data.Lists = (data.Lists ?? []).Where(l => l is not null).ToList();
        data.Cards = (data.Cards ?? []).Where(c => c is not null).ToList();
        data.Templates = (data.Templates ?? []).Where(t => t is not null).ToList();
        data.Activity = (data.Activity ?? []).Where(a => a is not null).ToList();
        data.Settings = SanitizeSettings(data.Settings);

        // ---------------------------------------------------------------- workspaces
        var workspaceIds = new HashSet<string>();
        data.Workspaces = data.Workspaces.Where(w =>
        {
            w.Id = FixId(w.Id);
            if (!workspaceIds.Add(w.Id))
            {
                sink.Note("Removed duplicate workspaces");
                return false;
            }
            w.Name = NonEmpty(Text(w.Name, ImportLimits.Name), "Imported workspace");
            w.Description = Text(w.Description, ImportLimits.Description);
            w.Icon = Text(w.Icon, ImportLimits.Icon);
            w.Color = Palette.OrDefault(w.Color);
            w.Position = Finite(w.Position);
            FixArchived(w);
            return true;
        }).ToList();

        // ---------------------------------------------------------------- boards
        var boards = new Dictionary<string, Board>();
        Workspace? recovered = null;
        data.Boards = data.Boards.Where(b =>
        {
            b.Id = FixId(b.Id);
            if (boards.ContainsKey(b.Id))
            {
                sink.Note("Removed duplicate boards");
                return false;
            }
            boards[b.Id] = b;
            b.Name = NonEmpty(Text(b.Name, ImportLimits.Name), "Imported board");
            b.Description = Text(b.Description, ImportLimits.Description);
            b.BackgroundColor = Palette.OrDefault(b.BackgroundColor);
            b.BackgroundImageFileId = OptionalText(b.BackgroundImageFileId, ImportLimits.FileId);
            b.Position = Finite(b.Position);
            FixArchived(b);
            b.Settings ??= new BoardSettings();
            b.Settings.DefaultView = Defined(b.Settings.DefaultView);
            b.Settings.DueSoonDays = Math.Clamp(b.Settings.DueSoonDays, 0, 365);
            b.Labels = SanitizeLabels(b.Labels, sink);
            b.CustomFields = SanitizeFields(b.CustomFields, sink);
            b.Rules = (b.Rules ?? []).Where(r => r is not null).ToList();

            if (scope != ExportScope.Board && !workspaceIds.Contains(b.WorkspaceId ?? ""))
            {
                if (recovered is null)
                {
                    recovered = new Workspace { Name = "Recovered boards", Color = "gray", Position = Ordering.After(data.Workspaces.Select(w => w.Position)) };
                    data.Workspaces.Add(recovered);
                    workspaceIds.Add(recovered.Id);
                }
                sink.Note("Boards whose workspace was missing were put into a \"Recovered boards\" workspace");
                b.WorkspaceId = recovered.Id;
            }
            b.WorkspaceId ??= "";
            return true;
        }).ToList();

        // ---------------------------------------------------------------- lists
        var lists = new Dictionary<string, BoardList>();
        data.Lists = data.Lists.Where(l =>
        {
            l.Id = FixId(l.Id);
            if (lists.ContainsKey(l.Id))
            {
                sink.Note("Removed duplicate lists");
                return false;
            }
            if (l.BoardId is null || !boards.ContainsKey(l.BoardId))
            {
                sink.Note("Removed lists whose board is missing");
                return false;
            }
            lists[l.Id] = l;
            l.Name = NonEmpty(Text(l.Name, ImportLimits.Name), "Untitled list");
            l.Position = Finite(l.Position);
            l.WipLimit = l.WipLimit is > 0 ? Math.Min(l.WipLimit.Value, 10_000) : null;
            FixArchived(l);
            return true;
        }).ToList();

        // ---------------------------------------------------------------- rules (need lists)
        foreach (var board in data.Boards)
        {
            board.Rules = SanitizeRules(board.Rules, id => id is not null && lists.TryGetValue(id, out var l) && l.BoardId == board.Id,
                id => id is not null && board.FindLabel(id) is not null, sink);
        }

        // ---------------------------------------------------------------- cards
        var cards = new Dictionary<string, TaskCard>();
        data.Cards = data.Cards.Where(c =>
        {
            c.Id = FixId(c.Id);
            if (cards.ContainsKey(c.Id))
            {
                sink.Note("Removed duplicate cards");
                return false;
            }
            if (c.BoardId is null || !boards.TryGetValue(c.BoardId, out var board))
            {
                sink.Note("Removed cards whose board is missing");
                return false;
            }
            if (c.ListId is null || !lists.TryGetValue(c.ListId, out var list) || list.BoardId != board.Id)
            {
                sink.Note("Removed cards whose list is missing");
                return false;
            }
            cards[c.Id] = c;
            SanitizeCard(c, board, id => id is not null && lists.TryGetValue(id, out var l) && l.BoardId == board.Id, sink);
            return true;
        }).ToList();

        foreach (var card in data.Cards)
        {
            if (card.RecurrenceSourceId is not null && !cards.ContainsKey(card.RecurrenceSourceId))
            {
                card.RecurrenceSourceId = null;
                card.OccurrenceDate = null;
            }
            var board = boards[card.BoardId];
            card.AutomationMarks = card.AutomationMarks.Where(m => board.Rules.Any(r => r.Id == m)).Distinct().ToList();
        }

        foreach (var board in data.Boards)
        {
            var max = 0;
            foreach (var card in data.Cards)
            {
                if (card.BoardId == board.Id) max = Math.Max(max, card.Number);
            }
            board.NextCardNumber = Math.Max(Math.Max(board.NextCardNumber, 1), max + 1);
        }

        // ---------------------------------------------------------------- activity
        var activityIds = new HashSet<string>();
        data.Activity = data.Activity.Where(a =>
        {
            if (a.BoardId is null || !boards.ContainsKey(a.BoardId))
            {
                sink.Note("Removed activity entries of boards that are not in the file");
                return false;
            }
            if (!Enum.IsDefined(a.Action))
            {
                sink.Note("Removed activity entries with an unknown action");
                return false;
            }
            a.Id = FixId(a.Id);
            if (!activityIds.Add(a.Id)) a.Id = Ids.New();
            a.CardId = OptionalText(a.CardId, ImportLimits.Id);
            a.Entity = Text(a.Entity, ImportLimits.ActivityText);
            a.OldValue = a.OldValue is null ? null : Text(a.OldValue, ImportLimits.ActivityText);
            a.NewValue = a.NewValue is null ? null : Text(a.NewValue, ImportLimits.ActivityText);
            return true;
        }).ToList();

        // ---------------------------------------------------------------- templates
        var templateIds = new HashSet<string>();
        data.Templates = data.Templates.Where(t =>
        {
            t.Id = FixId(t.Id);
            if (!templateIds.Add(t.Id))
            {
                sink.Note("Removed duplicate templates");
                return false;
            }
            SanitizeTemplate(t, sink);
            return true;
        }).ToList();
    }

    private static void SanitizeCard(TaskCard c, Board board, Func<string?, bool> isList, WarningSink sink)
    {
        c.Title = NonEmpty(Text(c.Title, ImportLimits.Name), "Untitled card");
        c.Description = Text(c.Description, ImportLimits.Description);
        c.Number = Math.Max(0, c.Number);
        c.Position = Finite(c.Position);
        c.Priority = Defined(c.Priority);
        FixArchived(c);

        var labels = c.LabelIds ?? [];
        c.LabelIds = labels.Where(id => id is not null && board.FindLabel(id) is not null).Distinct().ToList();
        if (c.LabelIds.Count != labels.Count) sink.Note("Removed label references to labels that do not exist on the board");

        if (c.DueDate is null) c.DueTime = null;
        if (!c.IsComplete) c.CompletedAt = null;

        var values = c.CustomFieldValues ?? [];
        c.CustomFieldValues = [];
        foreach (var (key, value) in values)
        {
            if (key is null || value is null || board.FindField(key) is not { } field)
            {
                sink.Note("Removed custom field values for unknown fields");
                continue;
            }
            if (field.Type == CustomFieldType.Url)
            {
                if (value.Length > ImportLimits.Url || !Links.TryNormalize(value, out var url))
                {
                    sink.Note("Removed link fields that are not http or https addresses");
                    continue;
                }
                c.CustomFieldValues[key] = url;
                continue;
            }
            c.CustomFieldValues[key] = Text(value, ImportLimits.FieldValue);
        }

        c.CoverColor = c.CoverColor is null ? null : Palette.IsValid(c.CoverColor) ? c.CoverColor : null;

        c.Subtasks = (c.Subtasks ?? []).Where(s => s is not null).ToList();
        var subtaskIds = new HashSet<string>();
        foreach (var subtask in c.Subtasks)
        {
            subtask.Id = UniqueId(subtask.Id, subtaskIds);
            subtask.Title = NonEmpty(Text(subtask.Title, ImportLimits.Name), "Untitled subtask");
            subtask.Notes = Text(subtask.Notes, ImportLimits.Description);
            subtask.Status = Defined(subtask.Status);
            if (subtask.Status != SubtaskStatus.Done) subtask.CompletedAt = null;
        }

        c.Checklists = (c.Checklists ?? []).Where(l => l is not null).ToList();
        var checklistIds = new HashSet<string>();
        foreach (var checklist in c.Checklists)
        {
            checklist.Id = UniqueId(checklist.Id, checklistIds);
            checklist.Title = NonEmpty(Text(checklist.Title, ImportLimits.Name), "Checklist");
            checklist.Items = (checklist.Items ?? []).Where(i => i is not null).ToList();
            var itemIds = new HashSet<string>();
            foreach (var item in checklist.Items)
            {
                item.Id = UniqueId(item.Id, itemIds);
                item.Text = Text(item.Text, ImportLimits.Name);
                if (!item.IsComplete) item.CompletedAt = null;
            }
        }

        var attachmentIds = new HashSet<string>();
        c.Attachments = (c.Attachments ?? []).Where(a =>
        {
            if (a is null) return false;
            if (!Enum.IsDefined(a.Kind))
            {
                sink.Note("Removed attachments of an unknown kind");
                return false;
            }
            a.Id = UniqueId(a.Id, attachmentIds);
            a.Name = Text(a.Name, ImportLimits.Name);
            a.ContentType = Text(a.ContentType, ImportLimits.ContentType);
            a.Size = Math.Max(0, a.Size);
            if (a.Kind == AttachmentKind.Link)
            {
                if (a.Url is null || a.Url.Length > ImportLimits.Url || !Links.TryNormalize(a.Url, out var url))
                {
                    sink.Note("Removed link attachments with an unsafe or invalid URL");
                    return false;
                }
                a.Url = url;
                a.FileId = null;
                if (a.Name.Length == 0) a.Name = Links.Describe(url);
            }
            else
            {
                a.FileId = OptionalText(a.FileId, ImportLimits.FileId);
                if (a.FileId is null)
                {
                    sink.Note("Removed file attachments without a file id");
                    return false;
                }
                a.Url = null;
                if (a.Name.Length == 0) a.Name = "File";
            }
            return true;
        }).ToList();

        var commentIds = new HashSet<string>();
        c.Comments = (c.Comments ?? []).Where(x => x is not null).ToList();
        foreach (var comment in c.Comments)
        {
            comment.Id = UniqueId(comment.Id, commentIds);
            comment.Text = Text(comment.Text, ImportLimits.Comment);
        }

        if (c.Recurrence is { } rule)
        {
            if (!Enum.IsDefined(rule.Frequency))
            {
                sink.Note("Removed recurrence rules with an unknown frequency");
                c.Recurrence = null;
            }
            else
            {
                rule.Interval = Math.Clamp(rule.Interval, 1, 365);
                rule.DayOfMonth = rule.DayOfMonth is >= 1 and <= 31 ? rule.DayOfMonth : null;
                rule.DaysOfWeek = (rule.DaysOfWeek ?? []).Where(d => Enum.IsDefined(d)).Distinct().ToList();
                if (!isList(rule.TargetListId)) rule.TargetListId = null;
            }
        }
        c.AutomationMarks = (c.AutomationMarks ?? []).Where(m => m is not null).ToList();
    }

    internal static List<Label> SanitizeLabels(List<Label>? labels, WarningSink sink)
    {
        var ids = new HashSet<string>();
        var result = new List<Label>();
        foreach (var label in labels ?? [])
        {
            if (label is null) continue;
            label.Id = FixId(label.Id);
            if (!ids.Add(label.Id))
            {
                sink.Note("Removed duplicate labels");
                continue;
            }
            label.Name = Text(label.Name, ImportLimits.Name);
            if (!Palette.IsValid(label.Color)) sink.Note("Replaced unknown colors with the default color");
            label.Color = Palette.OrDefault(label.Color);
            result.Add(label);
        }
        return result;
    }

    internal static List<CustomFieldDefinition> SanitizeFields(List<CustomFieldDefinition>? fields, WarningSink sink)
    {
        var ids = new HashSet<string>();
        var result = new List<CustomFieldDefinition>();
        foreach (var field in fields ?? [])
        {
            if (field is null) continue;
            if (!Enum.IsDefined(field.Type))
            {
                sink.Note("Removed custom fields of an unknown type");
                continue;
            }
            field.Id = FixId(field.Id);
            if (!ids.Add(field.Id))
            {
                sink.Note("Removed duplicate custom fields");
                continue;
            }
            field.Name = NonEmpty(Text(field.Name, ImportLimits.Name), field.Type.ToString());
            field.Options = (field.Options ?? [])
                .Where(o => o is not null)
                .Select(o => Text(o, ImportLimits.Name).Trim())
                .Where(o => o.Length > 0)
                .Distinct()
                .Take(ImportLimits.FieldOptions)
                .ToList();
            result.Add(field);
        }
        return result;
    }

    internal static List<AutomationRule> SanitizeRules(List<AutomationRule>? rules, Func<string?, bool> isList, Func<string?, bool> isLabel, WarningSink sink)
    {
        var ids = new HashSet<string>();
        var result = new List<AutomationRule>();
        foreach (var rule in rules ?? [])
        {
            if (rule is null) continue;
            if (!Enum.IsDefined(rule.Trigger) || !Enum.IsDefined(rule.Action))
            {
                sink.Note("Removed automation rules with an unknown trigger or action");
                continue;
            }
            rule.Id = UniqueId(rule.Id, ids);
            rule.Days = Math.Clamp(rule.Days, 0, 3650);
            if (!isList(rule.TriggerListId)) rule.TriggerListId = null;
            if (!isList(rule.ActionListId)) rule.ActionListId = null;
            if (!isLabel(rule.ActionLabelId)) rule.ActionLabelId = null;
            var broken = (rule.Trigger is RuleTrigger.CardEntersList or RuleTrigger.CardLeavesList && rule.TriggerListId is null)
                || (rule.Action is RuleAction.AddLabel or RuleAction.RemoveLabel && rule.ActionLabelId is null)
                || (rule.Action is RuleAction.MoveToList && rule.ActionListId is null);
            if (broken)
            {
                sink.Note("Removed automation rules that refer to missing lists or labels");
                continue;
            }
            result.Add(rule);
        }
        return result;
    }

    private static void SanitizeTemplate(BoardTemplate t, WarningSink sink)
    {
        t.IsBuiltIn = false;
        t.Name = NonEmpty(Text(t.Name, ImportLimits.Name), "Imported template");
        t.Description = Text(t.Description, ImportLimits.Description);
        t.BackgroundColor = Palette.OrDefault(t.BackgroundColor);
        t.Lists = (t.Lists ?? []).Select(l => NonEmpty(Text(l, ImportLimits.Name), "Untitled list")).ToList();
        t.Labels = SanitizeLabels(t.Labels, sink);
        t.CustomFields = SanitizeFields(t.CustomFields, sink);
        var listCount = t.Lists.Count;
        bool IsIndex(string? s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < listCount;
        t.Rules = SanitizeRules(t.Rules, IsIndex, id => id is not null && t.Labels.Any(l => l.Id == id), sink);
        t.Cards = (t.Cards ?? []).Where(c => c is not null && c.ListIndex >= 0 && c.ListIndex < listCount).ToList();
        foreach (var card in t.Cards)
        {
            card.Title = NonEmpty(Text(card.Title, ImportLimits.Name), "Untitled card");
            card.Description = Text(card.Description, ImportLimits.Description);
            card.Priority = Defined(card.Priority);
            card.LabelIds = (card.LabelIds ?? []).Where(id => id is not null && t.Labels.Any(l => l.Id == id)).Distinct().ToList();
            card.Subtasks = (card.Subtasks ?? []).Where(s => s is not null).ToList();
            foreach (var subtask in card.Subtasks)
            {
                subtask.Id = FixId(subtask.Id);
                subtask.Title = NonEmpty(Text(subtask.Title, ImportLimits.Name), "Untitled subtask");
                subtask.Notes = Text(subtask.Notes, ImportLimits.Description);
                subtask.Status = SubtaskStatus.ToDo;
                subtask.DueDate = null;
                subtask.CompletedAt = null;
            }
            card.Checklists = (card.Checklists ?? []).Where(c => c is not null).ToList();
            foreach (var checklist in card.Checklists)
            {
                checklist.Id = FixId(checklist.Id);
                checklist.Title = NonEmpty(Text(checklist.Title, ImportLimits.Name), "Checklist");
                checklist.Items = (checklist.Items ?? []).Where(i => i is not null).ToList();
                foreach (var item in checklist.Items)
                {
                    item.Id = FixId(item.Id);
                    item.Text = Text(item.Text, ImportLimits.Name);
                }
            }
        }
    }

    private static AppSettings SanitizeSettings(AppSettings? settings)
    {
        settings ??= new AppSettings();
        var defaults = new AppSettings();
        if (settings.MaxAttachmentBytes <= 0 || settings.MaxAttachmentBytes > 1L << 30) settings.MaxAttachmentBytes = defaults.MaxAttachmentBytes;
        settings.UndoDepth = settings.UndoDepth <= 0 ? defaults.UndoDepth : Math.Min(settings.UndoDepth, 1000);
        return settings;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Null becomes empty; text is cut at <paramref name="max"/> chars (never inside a surrogate pair); NULs are removed.</summary>
    internal static string Text(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains('\0', StringComparison.Ordinal)) value = value.Replace("\0", "", StringComparison.Ordinal);
        if (value.Length <= max) return value;
        var cut = max;
        if (cut > 0 && char.IsHighSurrogate(value[cut - 1])) cut--;
        return value[..cut];
    }

    private static string? OptionalText(string? value, int max)
    {
        var text = Text(value, max).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string NonEmpty(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    /// <summary>Keeps a usable id; replaces missing, overlong or control-character ids with a fresh one.</summary>
    internal static string FixId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > ImportLimits.Id || id.Any(char.IsControl)) return Ids.New();
        return id;
    }

    private static string UniqueId(string? id, HashSet<string> used)
    {
        var fixedId = FixId(id);
        while (!used.Add(fixedId)) fixedId = Ids.New();
        return fixedId;
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;

    private static T Defined<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value : default;

    private static void FixArchived(IArchivable item)
    {
        if (!item.IsArchived) item.ArchivedAt = null;
    }
}
