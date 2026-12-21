using System.Globalization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>Exports a board's cards as CSV (one row per card, in board order).</summary>
public static class CsvExport
{
    public static readonly IReadOnlyList<string> StandardColumns =
    [
        "Number", "Title", "Description", "List", "Labels", "Priority", "Start date", "Due date", "Due time",
        "Complete", "Completed at", "Subtasks done", "Subtasks total", "Checklist done", "Checklist total", "Attachments", "Comments",
        "Created", "Updated", "Archived",
    ];

    /// <summary>
    /// CSV text with the <see cref="StandardColumns"/> and then one column per custom field (by name).
    /// Archived lists and cards are left out unless <paramref name="includeArchived"/>. Cells are
    /// protected against formula injection.
    /// </summary>
    public static string Board(ProjectStore store, string boardId, bool includeArchived = false) =>
        Csv.Write(Rows(store, boardId, includeArchived));

    /// <summary>The header row and one row per card, before CSV encoding.</summary>
    public static List<IReadOnlyList<string>> Rows(ProjectStore store, string boardId, bool includeArchived = false)
    {
        var board = store.FindBoard(boardId) ?? throw new ArgumentException("Unknown board.", nameof(boardId));
        var header = new List<string>(StandardColumns);
        header.AddRange(board.CustomFields.Select(f => f.Name));
        var rows = new List<IReadOnlyList<string>> { header };

        foreach (var list in store.ListsOf(board.Id))
        {
            if (list.IsArchived && !includeArchived) continue;
            foreach (var card in store.CardsIn(list.Id))
            {
                if (card.IsArchived && !includeArchived) continue;
                var (done, total) = card.ChecklistProgress();
                var (subtasksDone, subtasksTotal) = card.SubtaskProgress();
                var row = new List<string>
                {
                    Int(card.Number),
                    card.Title,
                    card.Description,
                    list.Name,
                    string.Join("; ", card.LabelIds.Select(board.FindLabel).OfType<Label>().Select(l => l.Name.Length > 0 ? l.Name : l.Color)),
                    card.Priority == Priority.None ? "" : card.Priority.ToString(),
                    Date(card.StartDate),
                    Date(card.DueDate),
                    card.DueDate is not null && card.DueTime is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "",
                    YesNo(card.IsComplete),
                    Instant(card.CompletedAt),
                    Int(subtasksDone),
                    Int(subtasksTotal),
                    Int(done),
                    Int(total),
                    Int(card.Attachments.Count),
                    Int(card.Comments.Count),
                    Instant(card.CreatedAt),
                    Instant(card.UpdatedAt),
                    YesNo(card.IsArchived || list.IsArchived),
                };
                foreach (var field in board.CustomFields)
                    row.Add(card.CustomFieldValues.TryGetValue(field.Id, out var value) ? value : "");
                rows.Add(row);
            }
        }
        return rows;
    }

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string YesNo(bool value) => value ? "yes" : "no";
    private static string Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    private static string Instant(DateTimeOffset? value) =>
        value is { } v && v != default ? v.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture) : "";
}
