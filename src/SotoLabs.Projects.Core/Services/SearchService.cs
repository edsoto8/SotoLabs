using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;
using System.Text.RegularExpressions;

namespace SotoLabs.Projects.Core.Services;

public enum SearchResultKind
{
    Workspace,
    Board,
    Card,
}

public sealed record SearchResult(
    SearchResultKind Kind,
    string Id,
    string Title,
    string Context,
    string? Snippet,
    string? BoardId,
    bool IsArchived);

/// <summary>Global search across workspaces, boards and cards (titles, descriptions, labels, subtasks, checklist items and comments).</summary>
public static partial class SearchService
{
    public static string[] Terms(string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Has(string? text, string term) =>
        text is not null && text.Contains(term, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>True when every term occurs in at least one searchable field of the card.</summary>
    public static bool CardMatches(TaskCard card, Board board, string[] terms)
    {
        foreach (var term in terms)
        {
            if (!CardHas(card, board, term)) return false;
        }
        return true;
    }

    private static bool CardHas(TaskCard card, Board board, string term)
    {
        if (Has(card.Title, term) || Has(card.Description, term)) return true;
        if (term.StartsWith('#') && int.TryParse(term.AsSpan(1), out var number) && card.Number == number) return true;
        foreach (var id in card.LabelIds)
        {
            if (Has(board.FindLabel(id)?.Name, term)) return true;
        }
        foreach (var subtask in card.Subtasks)
        {
            if (Has(subtask.Title, term) || Has(subtask.Notes, term)) return true;
        }
        foreach (var checklist in card.Checklists)
        {
            if (Has(checklist.Title, term)) return true;
            foreach (var item in checklist.Items)
            {
                if (Has(item.Text, term)) return true;
            }
        }
        foreach (var comment in card.Comments)
        {
            if (Has(comment.Text, term)) return true;
        }
        foreach (var attachment in card.Attachments)
        {
            if (Has(attachment.Name, term)) return true;
        }
        foreach (var value in card.CustomFieldValues.Values)
        {
            if (Has(value, term)) return true;
        }
        return false;
    }

    public static IReadOnlyList<SearchResult> Search(ProjectStore store, string query, int limit = 50, bool includeArchived = false)
    {
        var terms = Terms(query);
        if (terms.Length == 0) return [];
        var results = new List<SearchResult>();

        foreach (var workspace in store.OrderedWorkspaces())
        {
            if (workspace.IsArchived && !includeArchived) continue;
            if (terms.All(t => Has(workspace.Name, t) || Has(workspace.Description, t)))
                results.Add(new(SearchResultKind.Workspace, workspace.Id, workspace.Name, "Workspace", Excerpt(workspace.Description, terms[0]), null, workspace.IsArchived));
        }

        foreach (var board in store.Boards.Values.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var workspace = store.FindWorkspace(board.WorkspaceId);
            var boardArchived = board.IsArchived || workspace?.IsArchived == true;
            if (boardArchived && !includeArchived) continue;
            if (terms.All(t => Has(board.Name, t) || Has(board.Description, t)))
                results.Add(new(SearchResultKind.Board, board.Id, board.Name, workspace?.Name ?? "", Excerpt(board.Description, terms[0]), board.Id, boardArchived));
        }

        var cardResults = new List<SearchResult>();
        foreach (var board in store.Boards.Values)
        {
            var workspace = store.FindWorkspace(board.WorkspaceId);
            var boardArchived = board.IsArchived || workspace?.IsArchived == true;
            if (boardArchived && !includeArchived) continue;
            foreach (var card in store.CardsOf(board.Id))
            {
                var list = store.FindList(card.ListId);
                var archived = card.IsArchived || list?.IsArchived == true || boardArchived;
                if (archived && !includeArchived) continue;
                if (!CardMatches(card, board, terms)) continue;
                cardResults.Add(new(SearchResultKind.Card, card.Id, card.Title, $"{board.Name} › {list?.Name}",
                    Snippet(card, board, terms[0]), board.Id, archived));
            }
        }
        // Title matches first, then most recently updated.
        results.AddRange(cardResults
            .OrderByDescending(r => terms.All(t => Has(r.Title, t)))
            .ThenByDescending(r => store.FindCard(r.Id)?.UpdatedAt));
        return results.Take(limit).ToList();
    }

    private static string? Snippet(TaskCard card, Board board, string term)
    {
        if (Has(card.Title, term)) return Excerpt(card.Description, term) is { Length: > 0 } d ? d : null;
        if (Has(card.Description, term)) return Excerpt(card.Description, term);
        foreach (var subtask in card.Subtasks)
        {
            if (Has(subtask.Title, term)) return "Subtask: " + subtask.Title;
            if (Has(subtask.Notes, term)) return "Subtask: " + subtask.Title + " — " + Excerpt(subtask.Notes, term);
        }
        foreach (var item in card.Checklists.SelectMany(c => c.Items))
        {
            if (Has(item.Text, term)) return "Checklist: " + item.Text;
        }
        foreach (var comment in card.Comments)
        {
            if (Has(comment.Text, term)) return "Comment: " + Excerpt(comment.Text, term);
        }
        foreach (var id in card.LabelIds)
        {
            if (board.FindLabel(id) is { } label && Has(label.Name, term)) return "Label: " + label.Name;
        }
        return null;
    }

    private static string? Excerpt(string? text, string term)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = PlainText(text);
        var index = text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase);
        var start = Math.Max(0, index - 40);
        var length = Math.Min(text.Length - start, 120);
        var excerpt = text.Substring(start, length).ReplaceLineEndings(" ");
        return (start > 0 ? "…" : "") + excerpt + (start + length < text.Length ? "…" : "");
    }

    /// <summary>Drops lightweight Markdown marks so a snippet reads as plain text.</summary>
    internal static string PlainText(string text)
    {
        text = MarkdownLink().Replace(text, "$1");
        text = MarkdownBlockPrefix().Replace(text, "");
        return MarkdownEmphasis().Replace(text, "");
    }

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"^[ \t]*(#{1,6}|>|[-*+](?:[ \t]+\[[ xX]\])?|\d+\.)[ \t]+", RegexOptions.Multiline)]
    private static partial Regex MarkdownBlockPrefix();

    [GeneratedRegex(@"\*\*|__|~~|`")]
    private static partial Regex MarkdownEmphasis();
}
