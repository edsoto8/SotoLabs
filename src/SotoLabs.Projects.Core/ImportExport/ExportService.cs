using System.Text.Json;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>Writes SotoLabs Projects JSON exports. Archived records are included; nothing is modified.</summary>
public static class ExportService
{
    /// <summary>One board with all its lists, cards (archived included) and its activity.</summary>
    public static string ExportBoard(ProjectStore store, string boardId) => Serialize(CreateBoardDocument(store, boardId));

    /// <summary>One workspace with all its boards (archived included).</summary>
    public static string ExportWorkspace(ProjectStore store, string workspaceId) => Serialize(CreateWorkspaceDocument(store, workspaceId));

    /// <summary>A full backup: every workspace, board, list, card, custom template, activity and the settings.</summary>
    public static string ExportAll(ProjectStore store) => Serialize(CreateAllDocument(store));

    /// <summary>
    /// Distinct ids of locally stored files (file attachments and board background images) in a scope:
    /// one board when <paramref name="boardId"/> is given, else one workspace when
    /// <paramref name="workspaceId"/> is given, else everything. Archived records are included, as in
    /// the exports. Lets the UI embed the blobs of a backup.
    /// </summary>
    public static IReadOnlyList<string> ReferencedFileIds(ProjectStore store, string? boardId = null, string? workspaceId = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        IEnumerable<Board> boards = boardId is not null
            ? store.FindBoard(boardId) is { } found ? [found] : []
            : workspaceId is not null
                ? store.BoardsIn(workspaceId)
                : store.Boards.Values;
        var snapshot = new StoreSnapshot();
        foreach (var board in boards)
        {
            snapshot.Boards.Add(board);
            snapshot.Cards.AddRange(store.CardsOf(board.Id));
        }
        return ImportService.ReferencedFileIds(snapshot);
    }

    public static string Serialize(ExportDocument document) =>
        JsonSerializer.Serialize(document, ImportExportJsonContext.Default.ExportDocument);

    public static ExportDocument CreateBoardDocument(ProjectStore store, string boardId)
    {
        var board = store.FindBoard(boardId) ?? throw new ArgumentException("Unknown board.", nameof(boardId));
        var document = NewDocument(store, ExportScope.Board);
        AddBoard(store, document, board);
        return document;
    }

    public static ExportDocument CreateWorkspaceDocument(ProjectStore store, string workspaceId)
    {
        var workspace = store.FindWorkspace(workspaceId) ?? throw new ArgumentException("Unknown workspace.", nameof(workspaceId));
        var document = NewDocument(store, ExportScope.Workspace);
        document.Workspaces.Add(workspace);
        foreach (var board in store.BoardsIn(workspace.Id)) AddBoard(store, document, board);
        return document;
    }

    public static ExportDocument CreateAllDocument(ProjectStore store)
    {
        var document = NewDocument(store, ExportScope.All);
        var included = new HashSet<string>();
        foreach (var workspace in store.OrderedWorkspaces())
        {
            document.Workspaces.Add(workspace);
            foreach (var board in store.BoardsIn(workspace.Id))
            {
                AddBoard(store, document, board);
                included.Add(board.Id);
            }
        }
        // Boards whose workspace is gone (should not happen) are still backed up.
        foreach (var board in store.Boards.Values.Where(b => !included.Contains(b.Id)).OrderBy(b => b.CreatedAt))
            AddBoard(store, document, board);
        document.Templates.AddRange(store.Templates.Values.OrderBy(t => t.CreatedAt));
        document.Settings = store.Settings;
        return document;
    }

    private static ExportDocument NewDocument(ProjectStore store, ExportScope scope) => new()
    {
        ExportedAt = store.Clock.Now,
        Scope = ExportDocument.ScopeName(scope),
    };

    private static void AddBoard(ProjectStore store, ExportDocument document, Board board)
    {
        document.Boards.Add(board);
        var lists = store.ListsOf(board.Id);
        document.Lists.AddRange(lists);
        var listOrder = new Dictionary<string, int>();
        for (var i = 0; i < lists.Count; i++) listOrder[lists[i].Id] = i;
        document.Cards.AddRange(store.CardsOf(board.Id)
            .OrderBy(c => listOrder.TryGetValue(c.ListId, out var i) ? i : int.MaxValue)
            .ThenBy(c => c.Position)
            .ThenBy(c => c.CreatedAt));
        document.Activity.AddRange(store.ActivityOf(board.Id));
    }
}
