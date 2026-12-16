using System.Text;
using System.Text.RegularExpressions;

namespace SotoLabs.Notepad.Services;

/// <summary>
/// Derives a temporary name for an unsaved, untitled document from its first line, the way
/// Windows 11 Notepad names new tabs: plain words only, safe to use as a file name.
/// </summary>
public static partial class DocumentTitle
{
    /// <summary>Longest title, in characters. Longer lines are cut at a word boundary.</summary>
    public const int MaxLength = 40;

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    // Markdown-style line prefixes: headings, quotes, list bullets, numbered items, task boxes.
    [GeneratedRegex(@"^(?:\s*(?:#{1,6}|>|[-*+•]|\d{1,3}[.)]|\[[ xX]\])(?=\s|$))+", RegexOptions.CultureInvariant)]
    private static partial Regex LinePrefix();

    // Characters a file name can't contain, plus inline formatting marks.
    [GeneratedRegex(@"[\\/:*?""<>|`~_=\[\]{}^]+", RegexOptions.CultureInvariant)]
    private static partial Regex Unwanted();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    /// <summary>
    /// Returns the title for a document whose first non-blank line is <paramref name="firstLine"/>,
    /// or null when the line has no usable words (the tab then stays "Untitled").
    /// </summary>
    public static string? FromFirstLine(string? firstLine)
    {
        if (string.IsNullOrWhiteSpace(firstLine)) return null;

        var text = firstLine.Length > 400 ? firstLine[..400] : firstLine;
        text = RemoveControlCharacters(text);
        text = LinePrefix().Replace(text, " ");
        text = Unwanted().Replace(text, " ");
        text = Whitespace().Replace(text, " ").Trim();
        text = Truncate(text);

        // Windows doesn't allow a name that ends with a dot or space; trailing punctuation reads badly too.
        text = text.TrimEnd(' ', '.', ',', ';', '!', '-', '–', '—', '(', '\'', '"');
        text = text.TrimStart(' ', '.', ',', ';', '!', '-', '–', '—', ')', '\'', '"');

        if (text.Length == 0 || !text.Any(char.IsLetterOrDigit)) return null;
        if (ReservedNames.Contains(text)) return null;
        return text;
    }

    private static string RemoveControlCharacters(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(char.IsControl(c) || c is '\uFEFF' or '\u200B' ? ' ' : c);
        }

        return builder.ToString();
    }

    private static string Truncate(string text)
    {
        if (text.Length <= MaxLength) return text;
        var cut = text.LastIndexOf(' ', MaxLength);
        if (cut <= 0) cut = MaxLength;
        // Don't split a surrogate pair.
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text[..cut];
    }
}
