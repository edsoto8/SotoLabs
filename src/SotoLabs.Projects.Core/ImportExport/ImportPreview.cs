using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>The kind of file given to <see cref="ImportService.Preview(string)"/>.</summary>
public enum ImportFormat
{
    Unknown,
    /// <summary>A SotoLabs Projects export (<see cref="ExportDocument"/>).</summary>
    SotoLabs,
    /// <summary>A Trello board JSON export.</summary>
    Trello,
}

/// <summary>Record counts of an import file or of what an import created.</summary>
public sealed record ImportCounts(
    int Workspaces,
    int Boards,
    int Lists,
    int Cards,
    int Subtasks,
    int Checklists,
    int ChecklistItems,
    int Comments,
    int Attachments,
    int Labels,
    int Templates,
    int Activity)
{
    public static ImportCounts Of(StoreSnapshot data) => new(
        data.Workspaces.Count,
        data.Boards.Count,
        data.Lists.Count,
        data.Cards.Count,
        data.Cards.Sum(c => c.Subtasks.Count),
        data.Cards.Sum(c => c.Checklists.Count),
        data.Cards.Sum(c => c.Checklists.Sum(l => l.Items.Count)),
        data.Cards.Sum(c => c.Comments.Count),
        data.Cards.Sum(c => c.Attachments.Count),
        data.Boards.Sum(b => b.Labels.Count),
        data.Templates.Count,
        data.Activity.Count);
}

/// <summary>
/// The result of reading an import file: what it is, what it contains, and any problems. The
/// <see cref="Snapshot"/> holds the parsed and sanitized data; it is never put into a store directly
/// (imports copy it).
/// </summary>
public sealed class ImportPreview
{
    public ImportFormat Format { get; internal set; }
    /// <summary>Scope of a SotoLabs export. Trello imports are always <see cref="ExportScope.Board"/>.</summary>
    public ExportScope Scope { get; internal set; } = ExportScope.Board;
    /// <summary>The file's schema version before migration (0 when unknown).</summary>
    public int SchemaVersion { get; internal set; }
    public DateTimeOffset? ExportedAt { get; internal set; }
    public ImportCounts Counts { get; internal set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    public IReadOnlyList<string> BoardNames { get; internal set; } = [];
    /// <summary>Problems that prevent importing.</summary>
    public List<string> Errors { get; } = [];
    /// <summary>Things that were fixed, dropped or are not supported; the import can still go ahead.</summary>
    public List<string> Warnings { get; } = [];
    /// <summary>The parsed, sanitized data (null when the file could not be read).</summary>
    public StoreSnapshot? Snapshot { get; internal set; }
    /// <summary>Ids of locally stored files referenced by file attachments and board backgrounds.</summary>
    public IReadOnlyList<string> FileIds { get; internal set; } = [];

    public bool IsValid => Errors.Count == 0 && Snapshot is not null && Format != ImportFormat.Unknown;

    /// <summary>Board exports and Trello boards are imported into an existing workspace the user picks.</summary>
    public bool RequiresTargetWorkspace => Format == ImportFormat.Trello || Scope == ExportScope.Board;

    /// <summary>Only a SotoLabs full backup can replace all data.</summary>
    public bool CanReplaceAll => IsValid && Format == ImportFormat.SotoLabs && Scope == ExportScope.All;

    // Convenience counters for the UI.
    public int WorkspaceCount => Counts.Workspaces;
    public int BoardCount => Counts.Boards;
    public int ListCount => Counts.Lists;
    public int CardCount => Counts.Cards;
    public int SubtaskCount => Counts.Subtasks;
    public int ChecklistCount => Counts.Checklists;
    public int CommentCount => Counts.Comments;
    public int AttachmentCount => Counts.Attachments;
    public int LabelCount => Counts.Labels;
}

/// <summary>What <see cref="ImportService.ImportAsCopies"/> created.</summary>
public sealed class ImportResult
{
    public IReadOnlyList<string> WorkspaceIds { get; init; } = [];
    public IReadOnlyList<string> BoardIds { get; init; } = [];
    public IReadOnlyList<string> TemplateIds { get; init; } = [];
    public ImportCounts Counts { get; init; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    /// <summary>
    /// File ids referenced by the imported data, old id → id now used. Files keep their ids, so the map
    /// is the identity; the JavaScript layer restores (or checks for) the blob of each key.
    /// </summary>
    public IReadOnlyDictionary<string, string> FileIds { get; init; } = new Dictionary<string, string>();
}

/// <summary>Collects repeated sanitizer notes into one warning per kind with a count.</summary>
internal sealed class WarningSink
{
    private readonly List<string> order = [];
    private readonly Dictionary<string, int> counts = [];

    public void Note(string message, int count = 1)
    {
        if (count <= 0) return;
        if (!counts.TryGetValue(message, out var existing))
        {
            order.Add(message);
            existing = 0;
        }
        counts[message] = existing + count;
    }

    public void CopyTo(List<string> warnings)
    {
        foreach (var message in order)
        {
            var count = counts[message];
            warnings.Add(count == 1 ? message : $"{message} ({count}×)");
        }
    }
}
