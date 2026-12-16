using System.Text;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>Result of scanning text for line break sequences.</summary>
public sealed record LineEndingInfo(int CrLfCount, int LfCount, int CrCount)
{
    public int Total => CrLfCount + LfCount + CrCount;

    public bool IsMixed => (CrLfCount > 0 ? 1 : 0) + (LfCount > 0 ? 1 : 0) + (CrCount > 0 ? 1 : 0) > 1;

    /// <summary>The most frequent sequence, or <c>null</c> when the text has no line breaks.</summary>
    public LineEnding? Dominant
    {
        get
        {
            if (Total == 0) return null;
            if (CrLfCount >= LfCount && CrLfCount >= CrCount) return LineEnding.CrLf;
            return LfCount >= CrCount ? LineEnding.Lf : LineEnding.Cr;
        }
    }
}

/// <summary>
/// Explicit line-ending strategy: the editor always holds text normalized to LF (a browser
/// textarea normalizes CR and CRLF to LF anyway), and each document records the sequence
/// to write back. Conversion happens only when bytes are produced.
/// </summary>
public sealed class LineEndingService
{
    public LineEndingInfo Detect(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        var span = text.AsSpan();
        var i = span.IndexOfAny('\r', '\n');
        while (i >= 0)
        {
            if (span[i] == '\r')
            {
                if (i + 1 < span.Length && span[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                {
                    cr++;
                }
            }
            else
            {
                lf++;
            }

            var next = span[(i + 1)..].IndexOfAny('\r', '\n');
            i = next < 0 ? -1 : i + 1 + next;
        }

        return new LineEndingInfo(crlf, lf, cr);
    }

    /// <summary>Converts CRLF and lone CR to LF. Other characters (including U+2028) are untouched.</summary>
    public string Normalize(string text)
    {
        var first = text.IndexOf('\r');
        if (first < 0) return text;

        var sb = new StringBuilder(text.Length);
        sb.Append(text, 0, first);
        for (var i = first; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                sb.Append('\n');
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>Converts LF-normalized text to the requested line ending.</summary>
    public string Convert(string normalizedText, LineEnding target)
    {
        if (target == LineEnding.Lf) return normalizedText;
        return target == LineEnding.Cr
            ? normalizedText.Replace('\n', '\r')
            : normalizedText.Replace("\n", "\r\n", StringComparison.Ordinal);
    }
}
