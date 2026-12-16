using System.Text;

namespace SotoLabs.Notepad.Services;

public sealed record SearchMatch(int Index, int Length, bool Wrapped);

public sealed record ReplaceAllResult(int Count, int SegmentStart, int SegmentEnd, string Replacement);

public sealed record SearchOptions(bool MatchCase, bool WrapAround);

/// <summary>
/// Literal (non-regex) search over LF-normalized text. Matches are non-overlapping and the
/// match length always equals the query length (ordinal comparison, culture-independent).
/// </summary>
public sealed class SearchService
{
    private static StringComparison Comparison(bool matchCase) =>
        matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>First match at or after <paramref name="from"/>, wrapping to the start when allowed.</summary>
    public SearchMatch? FindNext(string text, string query, int from, SearchOptions options)
    {
        if (string.IsNullOrEmpty(query) || query.Length > text.Length) return null;
        from = Math.Clamp(from, 0, text.Length);
        var comparison = Comparison(options.MatchCase);

        var index = text.IndexOf(query, from, comparison);
        if (index >= 0) return new SearchMatch(index, query.Length, false);
        if (!options.WrapAround || from == 0) return null;

        index = text.IndexOf(query, 0, comparison);
        return index >= 0 ? new SearchMatch(index, query.Length, true) : null;
    }

    /// <summary>Last match that starts before <paramref name="before"/>, wrapping to the end when allowed.</summary>
    public SearchMatch? FindPrevious(string text, string query, int before, SearchOptions options)
    {
        if (string.IsNullOrEmpty(query) || query.Length > text.Length) return null;
        before = Math.Clamp(before, 0, text.Length);
        var comparison = Comparison(options.MatchCase);

        var index = LastIndexStartingBefore(text, query, before, comparison);
        if (index >= 0) return new SearchMatch(index, query.Length, false);
        if (!options.WrapAround || before >= text.Length) return null;

        index = LastIndexStartingBefore(text, query, text.Length, comparison);
        return index >= 0 && index >= before ? new SearchMatch(index, query.Length, true) : null;
    }

    private static int LastIndexStartingBefore(string text, string query, int before, StringComparison comparison)
    {
        // Matches must start at an index < before; the match itself may extend past it.
        var lastStart = Math.Min(before - 1, text.Length - query.Length);
        if (lastStart < 0) return -1;
        // string.LastIndexOf(value, startIndex) requires the whole match to end at or before startIndex.
        return text.LastIndexOf(query, lastStart + query.Length - 1, lastStart + query.Length, comparison);
    }

    /// <summary>Number of non-overlapping matches.</summary>
    public int CountMatches(string text, string query, bool matchCase)
    {
        if (string.IsNullOrEmpty(query)) return 0;
        var comparison = Comparison(matchCase);
        var count = 0;
        var index = text.IndexOf(query, 0, comparison);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(query, index + query.Length, comparison);
        }

        return count;
    }

    /// <summary>1-based ordinal of the match starting at <paramref name="matchIndex"/>, counting non-overlapping matches.</summary>
    public int MatchOrdinal(string text, string query, int matchIndex, bool matchCase)
    {
        if (string.IsNullOrEmpty(query)) return 0;
        var comparison = Comparison(matchCase);
        var ordinal = 0;
        var index = text.IndexOf(query, 0, comparison);
        while (index >= 0 && index <= matchIndex)
        {
            ordinal++;
            if (index == matchIndex) return ordinal;
            index = text.IndexOf(query, index + query.Length, comparison);
        }

        // The match overlaps a previous one; report its position among the non-overlapping set.
        return Math.Max(ordinal, 1);
    }

    /// <summary>True when the selected text is exactly a match for the query.</summary>
    public bool IsMatch(string text, int start, int end, string query, bool matchCase)
    {
        if (string.IsNullOrEmpty(query) || end - start != query.Length || start < 0 || end > text.Length) return false;
        return string.Compare(text, start, query, 0, query.Length, Comparison(matchCase)) == 0;
    }

    /// <summary>
    /// Replaces every non-overlapping match. Returns only the changed segment (first match to
    /// end of last match) so the editor can apply it as a single undoable edit.
    /// </summary>
    public ReplaceAllResult ReplaceAll(string text, string query, string replacement, bool matchCase)
    {
        if (string.IsNullOrEmpty(query)) return new ReplaceAllResult(0, 0, 0, "");
        var comparison = Comparison(matchCase);
        var first = text.IndexOf(query, 0, comparison);
        if (first < 0) return new ReplaceAllResult(0, 0, 0, "");

        var sb = new StringBuilder();
        var count = 0;
        var cursor = first;
        var index = first;
        var lastEnd = first;
        while (index >= 0)
        {
            sb.Append(text, cursor, index - cursor);
            sb.Append(replacement);
            count++;
            cursor = index + query.Length;
            lastEnd = cursor;
            index = text.IndexOf(query, cursor, comparison);
        }

        return new ReplaceAllResult(count, first, lastEnd, sb.ToString());
    }

    /// <summary>Number of logical lines (LF-separated). An empty document has one line.</summary>
    public int CountLines(string text)
    {
        var count = 1;
        var span = text.AsSpan();
        int i;
        while ((i = span.IndexOf('\n')) >= 0)
        {
            count++;
            span = span[(i + 1)..];
        }

        return count;
    }

    /// <summary>Offset of the first character of a 1-based logical line, or -1 when out of range.</summary>
    public int GetLineStart(string text, int line)
    {
        if (line < 1) return -1;
        var offset = 0;
        for (var current = 1; current < line; current++)
        {
            var next = text.IndexOf('\n', offset);
            if (next < 0) return -1;
            offset = next + 1;
        }

        return offset;
    }

    /// <summary>1-based line and column of an offset.</summary>
    public (int Line, int Column) GetPosition(string text, int index)
    {
        index = Math.Clamp(index, 0, text.Length);
        var span = text.AsSpan(0, index);
        var line = span.Count('\n') + 1;
        var lineStart = span.LastIndexOf('\n') + 1;
        return (line, index - lineStart + 1);
    }
}
