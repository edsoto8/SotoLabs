using System.Text.RegularExpressions;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>Options for searching inside text files.</summary>
public sealed class ContentOptions
{
    /// <summary>Text or regular expression to find. When empty, the free text of the query is used.</summary>
    public string Pattern { get; init; } = "";
    public bool Regex { get; init; }
    public bool MatchCase { get; init; }
    public bool WholeWord { get; init; }

    /// <summary>Files known to be larger are skipped; reads are capped at this size.</summary>
    public long MaxFileBytes { get; init; } = 1024 * 1024;

    /// <summary>Stop after reading this many files (results are then partial).</summary>
    public int MaxFiles { get; init; } = 5000;

    public int MaxMatchesPerFile { get; init; } = 50;
}

/// <summary>
/// Finds matching lines in text. Regular expressions use <see cref="RegexOptions.NonBacktracking"/>,
/// which runs in linear time, so a pathological pattern such as <c>(a+)+$</c> cannot freeze the
/// (single-threaded) app. Patterns NonBacktracking does not support (backreferences, lookarounds)
/// fall back to the backtracking engine with a short match timeout.
/// </summary>
public sealed class ContentMatcher
{
    public const int SnippetLength = 160;
    public static readonly TimeSpan FallbackTimeout = TimeSpan.FromMilliseconds(200);

    private readonly string? literal;
    private readonly StringComparison comparison;
    private readonly bool wholeWord;
    private readonly Regex? regex;

    private ContentMatcher(string? literal, StringComparison comparison, bool wholeWord, Regex? regex)
    {
        this.literal = literal;
        this.comparison = comparison;
        this.wholeWord = wholeWord;
        this.regex = regex;
    }

    /// <summary>True when the regex runs on the backtracking engine with a timeout.</summary>
    public bool UsesFallbackEngine { get; private init; }

    /// <summary>Set when a match timed out; that file's results are incomplete.</summary>
    public bool TimedOut { get; private set; }

    /// <summary>Builds a matcher, or returns null with a user-facing <paramref name="error"/>.</summary>
    public static ContentMatcher? Create(ContentOptions options, out string? error)
    {
        error = null;
        var pattern = options.Pattern;
        if (string.IsNullOrEmpty(pattern))
        {
            error = "Enter text to search for.";
            return null;
        }

        if (!options.Regex)
        {
            return new ContentMatcher(pattern, options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase,
                options.WholeWord, null);
        }

        var source = options.WholeWord ? $@"\b(?:{pattern})\b" : pattern;
        var flags = RegexOptions.CultureInvariant | RegexOptions.Multiline | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            return new ContentMatcher(null, default, false, new Regex(source, flags | RegexOptions.NonBacktracking));
        }
        catch (NotSupportedException)
        {
            // Backreferences, lookarounds, atomic groups: not supported by the linear-time engine.
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid regular expression: {ex.Message}";
            return null;
        }

        try
        {
            return new ContentMatcher(null, default, false, new Regex(source, flags, FallbackTimeout)) { UsesFallbackEngine = true };
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid regular expression: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// Matching lines (one entry per line, first match on the line), 1-based line numbers, up to
    /// <paramref name="maxMatches"/>. Works on spans: no per-line string allocations except snippets.
    /// </summary>
    public List<ContentMatch> FindMatches(string text, int maxMatches = 50)
    {
        var results = new List<ContentMatch>();
        if (text.Length == 0 || maxMatches <= 0) return results;
        var span = text.AsSpan();
        var lineNumber = 0;
        var pos = 0;
        while (pos <= span.Length)
        {
            lineNumber++;
            var rest = span[pos..];
            var nl = rest.IndexOf('\n');
            var line = nl < 0 ? rest : rest[..nl];
            if (line.Length > 0 && line[^1] == '\r') line = line[..^1];

            int start;
            int length;
            try
            {
                (start, length) = Find(line);
            }
            catch (RegexMatchTimeoutException)
            {
                TimedOut = true;
                return results;
            }

            if (start >= 0)
            {
                results.Add(Snippet(line, lineNumber, start, length));
                if (results.Count >= maxMatches) break;
            }

            if (nl < 0) break;
            pos += nl + 1;
        }

        return results;
    }

    /// <summary>First match in a line: (start, length) or (-1, 0).</summary>
    public (int Start, int Length) Find(ReadOnlySpan<char> line)
    {
        if (regex is not null)
        {
            foreach (var m in regex.EnumerateMatches(line))
            {
                // Zero-length matches (e.g. "^") still identify the line.
                return (m.Index, m.Length);
            }

            return (-1, 0);
        }

        var needle = literal.AsSpan();
        var offset = 0;
        while (offset <= line.Length - needle.Length)
        {
            var i = line[offset..].IndexOf(needle, comparison);
            if (i < 0) return (-1, 0);
            var at = offset + i;
            if (!wholeWord || IsWordBoundary(line, at, needle.Length)) return (at, needle.Length);
            offset = at + 1;
        }

        return (-1, 0);
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsWordBoundary(ReadOnlySpan<char> line, int start, int length) =>
        (start == 0 || !IsWord(line[start - 1]) || !IsWord(line[start]))
        && (start + length >= line.Length || !IsWord(line[start + length]) || !IsWord(line[start + length - 1]));

    /// <summary>Trims leading whitespace and cuts long lines to a window around the match.</summary>
    public static ContentMatch Snippet(ReadOnlySpan<char> line, int lineNumber, int start, int length)
    {
        var lead = 0;
        while (lead < start && lead < line.Length && (line[lead] == ' ' || line[lead] == '\t')) lead++;
        line = line[lead..];
        start -= lead;
        var prefix = "";
        var suffix = "";
        if (line.Length > SnippetLength)
        {
            var from = Math.Max(0, Math.Min(start - 60, line.Length - SnippetLength));
            var take = Math.Min(SnippetLength, line.Length - from);
            if (from > 0) prefix = "…";
            if (from + take < line.Length) suffix = "…";
            line = line.Slice(from, take);
            start -= from;
        }

        length = Math.Max(0, Math.Min(length, line.Length - start));
        var snippet = prefix + Sanitize(line) + suffix;
        return new ContentMatch(lineNumber, snippet, start + prefix.Length, length);
    }

    /// <summary>Control characters are replaced so snippets render as one plain line.</summary>
    private static string Sanitize(ReadOnlySpan<char> text)
    {
        var chars = text.ToArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '\t') chars[i] = ' ';
            else if (char.IsControl(chars[i])) chars[i] = '\uFFFD';
        }

        return new string(chars);
    }
}
