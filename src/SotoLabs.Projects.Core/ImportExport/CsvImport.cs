using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>Which CSV column (0-based, or -1 for none) holds each card property.</summary>
public sealed class CsvMapping
{
    public bool HasHeader { get; set; } = true;
    /// <summary>Required.</summary>
    public int Title { get; set; } = -1;
    public int Description { get; set; } = -1;
    /// <summary>List name; missing lists are created.</summary>
    public int List { get; set; } = -1;
    /// <summary>Label names separated by ';' (or ',' when there is no ';'); missing labels are created.</summary>
    public int Labels { get; set; } = -1;
    public int Priority { get; set; } = -1;
    public int StartDate { get; set; } = -1;
    public int DueDate { get; set; } = -1;
    public int DueTime { get; set; } = -1;
    public int Complete { get; set; } = -1;

    public bool IsValid => Title >= 0;

    private static readonly (string Field, string[] Names)[] Synonyms =
    [
        ("Title", ["title", "name", "cardname", "card", "cardtitle", "task", "taskname", "summary", "subject", "item"]),
        ("Description", ["description", "desc", "details", "notes", "note", "body", "content", "carddescription"]),
        ("List", ["list", "listname", "status", "column", "stage", "state", "bucket", "section"]),
        ("Labels", ["labels", "label", "tags", "tag", "categories", "category"]),
        ("Priority", ["priority", "prio", "importance", "severity"]),
        ("StartDate", ["startdate", "start", "begin", "begins", "startson", "startdatetime"]),
        ("DueDate", ["duedate", "due", "deadline", "dueon", "dueby", "enddate", "end", "duedatetime"]),
        ("DueTime", ["duetime", "time", "dueat"]),
        ("Complete", ["complete", "completed", "done", "iscomplete", "finished", "closed", "checked"]),
    ];

    /// <summary>Guesses the mapping from a header row by (case-, space- and punctuation-insensitive) column names.</summary>
    public static CsvMapping Guess(string[] header)
    {
        var mapping = new CsvMapping { HasHeader = true };
        var normalized = header.Select(Normalize).ToArray();
        var used = new HashSet<int>();
        foreach (var (field, names) in Synonyms)
        {
            // Prefer the earliest synonym (most specific) over the earliest column.
            var index = -1;
            foreach (var name in names)
            {
                index = Array.FindIndex(normalized, h => h == name);
                if (index >= 0 && !used.Contains(index)) break;
                index = -1;
            }
            if (index < 0) continue;
            used.Add(index);
            switch (field)
            {
                case "Title": mapping.Title = index; break;
                case "Description": mapping.Description = index; break;
                case "List": mapping.List = index; break;
                case "Labels": mapping.Labels = index; break;
                case "Priority": mapping.Priority = index; break;
                case "StartDate": mapping.StartDate = index; break;
                case "DueDate": mapping.DueDate = index; break;
                case "DueTime": mapping.DueTime = index; break;
                case "Complete": mapping.Complete = index; break;
            }
        }
        return mapping;
    }

    private static string Normalize(string? header) =>
        new((header ?? "").Trim().TrimStart('\uFEFF').ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}

/// <summary>What a CSV import did.</summary>
public sealed class CsvImportResult
{
    public IReadOnlyList<string> CardIds { get; init; } = [];
    public int Created => CardIds.Count;
    /// <summary>Rows that had data but no title.</summary>
    public int Skipped { get; init; }
    public IReadOnlyList<string> CreatedLists { get; init; } = [];
    public IReadOnlyList<string> CreatedLabels { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Creates cards on a board from CSV rows. One import is one undo step.</summary>
public static class CsvImport
{
    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy/MM/dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss",
        "yyyyMMdd", "d MMM yyyy", "MMM d, yyyy", "MMMM d, yyyy",
    ];

    public static CsvImportResult Import(ProjectStore store, string boardId, IReadOnlyList<string[]> rows, CsvMapping mapping, string defaultListId)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(mapping);
        var board = store.FindBoard(boardId) ?? throw new ArgumentException("Unknown board.", nameof(boardId));
        if (!mapping.IsValid) throw new ArgumentException("Choose the column that holds the card title.", nameof(mapping));
        var defaultList = store.FindList(defaultListId);
        if (defaultList is null || defaultList.BoardId != board.Id || defaultList.IsArchived)
            throw new ArgumentException("Choose an open list of this board for cards without a list.", nameof(defaultListId));

        return store.Mutate("Import CSV", scope => Run(scope, board, rows, mapping, defaultList));
    }

    private static CsvImportResult Run(ChangeScope scope, Board board, IReadOnlyList<string[]> rows, CsvMapping mapping, BoardList defaultList)
    {
        var store = scope.Store;
        var warnings = new WarningSink();
        var cardIds = new List<string>();
        var createdLists = new List<string>();
        var createdLabels = new List<string>();
        var skipped = 0;

        var lists = new Dictionary<string, BoardList>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in store.ActiveListsOf(board.Id)) lists.TryAdd(list.Name, list);
        var nextPosition = new Dictionary<string, double>();
        double NextPosition(BoardList list)
        {
            if (!nextPosition.TryGetValue(list.Id, out var position))
                position = Ordering.After(store.ActiveCardsIn(list.Id).Select(c => c.Position));
            nextPosition[list.Id] = position + Ordering.Step;
            return position;
        }

        scope.Touch(board);
        for (var r = mapping.HasHeader ? 1 : 0; r < rows.Count; r++)
        {
            var row = rows[r] ?? [];
            if (row.All(string.IsNullOrWhiteSpace)) continue; // blank line
            string Cell(int index) => index >= 0 && index < row.Length ? Csv.UnprotectFormula((row[index] ?? "").Trim()) : "";

            var title = Sanitizer.Text(Cell(mapping.Title), ImportLimits.Name).Trim();
            if (title.Length == 0)
            {
                skipped++;
                continue;
            }

            var list = defaultList;
            var listName = Sanitizer.Text(Cell(mapping.List), ImportLimits.Name).Trim();
            if (listName.Length > 0 && !lists.TryGetValue(listName, out list))
            {
                list = ListService.CreateIn(scope, board.Id, listName);
                lists[listName] = list;
                createdLists.Add(list.Name);
            }

            var card = new TaskCard
            {
                BoardId = board.Id,
                ListId = list!.Id,
                Number = board.NextCardNumber++,
                Title = title,
                Description = Sanitizer.Text(Cell(mapping.Description), ImportLimits.Description),
                Position = NextPosition(list),
            };

            foreach (var name in SplitLabels(Cell(mapping.Labels)))
            {
                var label = board.Labels.Find(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
                if (label is null)
                {
                    label = new Label { Name = name, Color = Palette.Keys[board.Labels.Count % Palette.Keys.Count] };
                    board.Labels.Add(label);
                    createdLabels.Add(name);
                }
                if (!card.LabelIds.Contains(label.Id)) card.LabelIds.Add(label.Id);
            }

            var priority = Cell(mapping.Priority);
            if (priority.Length > 0)
            {
                if (TryParsePriority(priority, out var p)) card.Priority = p;
                else warnings.Note("Unrecognized priorities were left empty");
            }

            var start = Cell(mapping.StartDate);
            if (start.Length > 0)
            {
                if (TryParseDate(start, out var date, out _)) card.StartDate = date;
                else warnings.Note("Unrecognized start dates were left empty");
            }

            var due = Cell(mapping.DueDate);
            if (due.Length > 0)
            {
                if (TryParseDate(due, out var date, out var time))
                {
                    card.DueDate = date;
                    card.DueTime = time;
                }
                else warnings.Note("Unrecognized due dates were left empty");
            }

            var dueTime = Cell(mapping.DueTime);
            if (dueTime.Length > 0)
            {
                if (card.DueDate is null) warnings.Note("Due times without a due date were ignored");
                else if (TryParseTime(dueTime, out var time)) card.DueTime = time;
                else warnings.Note("Unrecognized due times were ignored");
            }

            if (IsYes(Cell(mapping.Complete)))
            {
                card.IsComplete = true;
                card.CompletedAt = scope.Now;
            }

            scope.Add(card);
            scope.Log(board.Id, card.Id, ActivityAction.CardCreated, card.Title, null, list.Name);
            scope.Raise(new CardCreatedEvent(card.Id));
            cardIds.Add(card.Id);
        }

        var messages = new List<string>();
        warnings.CopyTo(messages);
        return new CsvImportResult
        {
            CardIds = cardIds,
            Skipped = skipped,
            CreatedLists = createdLists,
            CreatedLabels = createdLabels,
            Warnings = messages,
        };
    }

    internal static IEnumerable<string> SplitLabels(string cell)
    {
        if (cell.Length == 0) return [];
        var separator = cell.Contains(';', StringComparison.Ordinal) ? ';' : ',';
        return cell.Split(separator)
            .Select(s => Sanitizer.Text(s.Trim(), ImportLimits.Name))
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static bool TryParsePriority(string text, out Priority priority)
    {
        text = text.Trim();
        priority = Priority.None;
        if (text.Length == 0) return true;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            if (!Enum.IsDefined((Priority)number)) return false;
            priority = (Priority)number;
            return true;
        }
        if (!text.Contains(',', StringComparison.Ordinal) && Enum.TryParse(text, ignoreCase: true, out priority) && Enum.IsDefined(priority)) return true;
        priority = text.ToLowerInvariant() switch
        {
            "urgent" or "highest" or "blocker" or "critical" => Priority.Critical,
            "lowest" or "minor" or "trivial" => Priority.Low,
            "normal" or "moderate" or "med" => Priority.Medium,
            "major" or "hi" => Priority.High,
            "none" or "-" => Priority.None,
            _ => (Priority)(-1),
        };
        if (Enum.IsDefined(priority)) return true;
        priority = Priority.None;
        return false;
    }

    /// <summary>Parses yyyy-MM-dd or another invariant-culture date (optionally with a time of day).</summary>
    public static bool TryParseDate(string text, out DateOnly date, out TimeOnly? time)
    {
        text = text.Trim();
        time = null;
        date = default;
        // RoundtripKind keeps the written wall-clock date of "…Z" values instead of shifting it to this machine's zone.
        const DateTimeStyles styles = DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind;
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, styles, out var exact)
            || DateTime.TryParse(text, CultureInfo.InvariantCulture, styles, out exact))
        {
            date = DateOnly.FromDateTime(exact);
            if (exact.TimeOfDay != TimeSpan.Zero) time = new TimeOnly(exact.Hour, exact.Minute);
            return true;
        }
        return false;
    }

    public static bool TryParseTime(string text, out TimeOnly time)
    {
        text = text.Trim();
        if (TimeOnly.TryParseExact(text, ["HH:mm", "H:mm", "HH:mm:ss", "h:mm tt", "h tt", "htt", "h:mmtt"], CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time)
            || TimeOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time))
        {
            time = new TimeOnly(time.Hour, time.Minute);
            return true;
        }
        return false;
    }

    public static bool IsYes(string text) => text.Trim().ToLowerInvariant() is "yes" or "y" or "true" or "1" or "x" or "done" or "complete" or "completed" or "✓" or "✔";
}
