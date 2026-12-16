using System.Text;

namespace SotoLabs.Explorer.Services;

/// <summary>The first rows of a delimited text file, for the preview table.</summary>
public sealed class CsvTable
{
    public IReadOnlyList<string> Headers { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = [];
    public char Delimiter { get; init; } = ',';

    /// <summary>More rows exist (in the text read) than were returned.</summary>
    public bool Truncated { get; init; }

    /// <summary>Data rows parsed (excluding the header).</summary>
    public int RowCount => Rows.Count;

    /// <summary>The widest row, so ragged rows still get a column each.</summary>
    public int ColumnCount { get; init; }

    public string DelimiterName => Delimiter switch
    {
        ',' => "Comma",
        ';' => "Semicolon",
        '\t' => "Tab",
        '|' => "Pipe",
        _ => Delimiter.ToString(),
    };
}

/// <summary>
/// A small RFC 4180-style reader for previews: quoted fields (with embedded delimiters, quotes as
/// <c>""</c> and line breaks), CRLF / LF / CR line endings, a UTF-8 BOM, ragged rows, and
/// delimiter sniffing among comma, semicolon, tab and pipe. It reads at most <c>maxRows</c> data
/// rows; it is not a full CSV engine (SotoLabs has CSV Explorer for that).
/// </summary>
public static class CsvPreviewParser
{
    private static readonly char[] Candidates = [',', ';', '\t', '|'];

    public static CsvTable Parse(string text, int maxRows = 500, char? delimiter = null, string? extension = null)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var sep = delimiter ?? (extension is "tsv" ? '\t' : Sniff(text));
        var records = new List<List<string>>();
        var truncated = false;
        var field = new StringBuilder();
        var record = new List<string>();
        var quoted = false;
        var fieldStarted = false;
        var i = 0;

        void EndField()
        {
            record.Add(field.ToString());
            field.Clear();
            fieldStarted = false;
        }

        bool EndRecord()
        {
            EndField();
            // Skip blank lines (a single empty field).
            if (!(record.Count == 1 && record[0].Length == 0)) records.Add(record);
            record = [];
            // Header + maxRows data rows; one more tells us there is more.
            return records.Count > maxRows + 1;
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }

                    quoted = false;
                    i++;
                    continue;
                }

                field.Append(c);
                i++;
                continue;
            }

            if (c == '"' && !fieldStarted && field.Length == 0)
            {
                quoted = true;
                fieldStarted = true;
                i++;
                continue;
            }

            if (c == sep)
            {
                EndField();
                i++;
                continue;
            }

            if (c is '\r' or '\n')
            {
                i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                if (EndRecord())
                {
                    truncated = true;
                    break;
                }

                continue;
            }

            field.Append(c);
            fieldStarted = true;
            i++;
        }

        if (!truncated && (field.Length > 0 || record.Count > 0 || fieldStarted)) EndRecord();

        if (records.Count > maxRows + 1)
        {
            records.RemoveRange(maxRows + 1, records.Count - maxRows - 1);
            truncated = true;
        }

        var width = records.Count == 0 ? 0 : records.Max(r => r.Count);
        var headers = records.Count == 0 ? new List<string>() : records[0];
        var paddedHeaders = new List<string>(width);
        for (var c = 0; c < width; c++)
        {
            var h = c < headers.Count ? headers[c] : "";
            paddedHeaders.Add(h.Length == 0 ? $"Column {c + 1}" : h);
        }

        return new CsvTable
        {
            Headers = paddedHeaders,
            Rows = records.Skip(1).Select(r => (IReadOnlyList<string>)r).ToList(),
            Delimiter = sep,
            Truncated = truncated,
            ColumnCount = width,
        };
    }

    /// <summary>
    /// Picks the candidate that splits the first few lines (outside quotes) most consistently:
    /// highest count that is the same on every sampled line, falling back to the highest total.
    /// </summary>
    public static char Sniff(string text)
    {
        var lines = SampleLines(text, 10);
        if (lines.Count == 0) return ',';
        char best = ',';
        var bestScore = -1.0;
        foreach (var d in Candidates)
        {
            var counts = lines.Select(l => CountOutsideQuotes(l, d)).ToList();
            var first = counts[0];
            if (first == 0) continue;
            var consistent = counts.All(n => n == first);
            var score = consistent ? 1000 + first : counts.Sum() / (double)counts.Count;
            if (score > bestScore)
            {
                bestScore = score;
                best = d;
            }
        }

        return best;
    }

    private static List<string> SampleLines(string text, int max)
    {
        var lines = new List<string>();
        var start = 0;
        var quoted = false;
        for (var i = 0; i < text.Length && lines.Count < max; i++)
        {
            var c = text[i];
            if (c == '"') quoted = !quoted;
            if (!quoted && (c == '\n' || c == '\r'))
            {
                if (i > start) lines.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                start = i + 1;
            }
        }

        if (lines.Count < max && start < text.Length) lines.Add(text[start..]);
        return lines;
    }

    private static int CountOutsideQuotes(string line, char d)
    {
        var n = 0;
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"') quoted = !quoted;
            else if (c == d && !quoted) n++;
        }

        return n;
    }
}
