using System.Text;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>RFC 4180 CSV reading and writing.</summary>
public static class Csv
{
    /// <summary>
    /// Parses CSV text into rows. Handles quoted fields with commas, escaped quotes ("") and line breaks;
    /// CRLF, LF and CR line endings; a leading byte order mark; ragged rows (rows keep their own length).
    /// A trailing line break does not produce an empty row; an empty line produces a row with one empty field.
    /// An unterminated quoted field runs to the end of the text.
    /// </summary>
    public static List<string[]> Parse(string? text)
    {
        var rows = new List<string[]>();
        if (string.IsNullOrEmpty(text)) return rows;
        var i = text[0] == '\uFEFF' ? 1 : 0;
        if (i >= text.Length) return rows;

        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldStarted = false; // true once the current row has any content or delimiter

        while (i < text.Length)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }
                    inQuotes = false;
                    i++;
                    continue;
                }
                field.Append(ch);
                i++;
                continue;
            }

            switch (ch)
            {
                case '"' when field.Length == 0:
                    inQuotes = true;
                    fieldStarted = true;
                    i++;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    fieldStarted = true;
                    i++;
                    break;
                case '\r':
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add([.. row]);
                    row.Clear();
                    fieldStarted = false;
                    i += ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                    break;
                default:
                    // Lenient: a stray quote inside an unquoted field is kept as text.
                    field.Append(ch);
                    fieldStarted = true;
                    i++;
                    break;
            }
        }

        if (fieldStarted || field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add([.. row]);
        }
        return rows;
    }

    /// <summary>Writes rows as CSV with CRLF line endings, guarding against formula injection (see <see cref="ProtectFormula"/>).</summary>
    public static string Write(IEnumerable<IReadOnlyList<string>> rows) => Write(rows, protectFormulas: true);

    /// <summary>
    /// Writes rows as CSV with CRLF line endings. Fields are quoted only when needed (comma, quote, line
    /// break, or leading/trailing whitespace). With <paramref name="protectFormulas"/>, cells that a
    /// spreadsheet would run as a formula get a leading apostrophe.
    /// </summary>
    public static string Write(IEnumerable<IReadOnlyList<string>> rows, bool protectFormulas)
    {
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Count; c++)
            {
                if (c > 0) sb.Append(',');
                var value = row[c] ?? "";
                if (protectFormulas) value = ProtectFormula(value);
                AppendField(sb, value);
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// CSV injection guard: a cell starting with =, +, -, @, tab or carriage return gets a leading
    /// apostrophe so spreadsheets show it as text instead of evaluating it.
    /// </summary>
    public static string ProtectFormula(string value) =>
        value.Length > 0 && IsFormulaStart(value[0]) ? "'" + value : value;

    /// <summary>Reverses <see cref="ProtectFormula"/> when importing a cell this app (or a careful tool) exported.</summary>
    public static string UnprotectFormula(string value) =>
        value.Length > 1 && value[0] == '\'' && IsFormulaStart(value[1]) ? value[1..] : value;

    private static bool IsFormulaStart(char c) => c is '=' or '+' or '-' or '@' or '\t' or '\r';

    private static void AppendField(StringBuilder sb, string value)
    {
        var needsQuotes = value.Length > 0 && (
            value.AsSpan().IndexOfAny(",\"\r\n") >= 0
            || char.IsWhiteSpace(value[0])
            || char.IsWhiteSpace(value[^1]));
        if (!needsQuotes)
        {
            sb.Append(value);
            return;
        }
        sb.Append('"').Append(value.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
    }
}
