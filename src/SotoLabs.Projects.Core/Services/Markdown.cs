using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SotoLabs.Projects.Core.Services;

/// <summary>
/// A small, safe Markdown subset for card descriptions and comments. All input is HTML-encoded first,
/// so raw HTML in the text is shown as text and can never execute. Only http/https links are produced,
/// and they open in a new tab with rel="noopener noreferrer nofollow".
/// Supported: # headings (1–3), paragraphs, line breaks, - / * / 1. lists, &gt; quotes, ``` code blocks,
/// `code`, **bold**, *italic* / _italic_, ~~strike~~, [text](url), bare URLs and --- rules.
/// </summary>
public static partial class Markdown
{
    public static string ToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? listType = null;
        var inCode = false;
        var code = new StringBuilder();

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            html.Append("<p>").Append(string.Join("<br>", paragraph.Select(Inline))).Append("</p>");
            paragraph.Clear();
        }

        void CloseList()
        {
            if (listType is null) return;
            html.Append("</").Append(listType).Append('>');
            listType = null;
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (inCode)
                {
                    html.Append("<pre><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
                    code.Clear();
                    inCode = false;
                }
                else
                {
                    FlushParagraph();
                    CloseList();
                    inCode = true;
                }
                continue;
            }
            if (inCode)
            {
                code.Append(raw).Append('\n');
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.Length == 0)
            {
                FlushParagraph();
                CloseList();
                continue;
            }

            var heading = HeadingPattern().Match(trimmed);
            if (heading.Success)
            {
                FlushParagraph();
                CloseList();
                var level = heading.Groups[1].Value.Length + 2; // # → h3, ## → h4, ### → h5 (fits inside a card dialog)
                html.Append("<h").Append(level).Append('>').Append(Inline(heading.Groups[2].Value)).Append("</h").Append(level).Append('>');
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushParagraph();
                CloseList();
                html.Append("<hr>");
                continue;
            }

            var bullet = BulletPattern().Match(trimmed);
            var ordered = OrderedPattern().Match(trimmed);
            if (bullet.Success || ordered.Success)
            {
                FlushParagraph();
                var type = bullet.Success ? "ul" : "ol";
                if (listType != type)
                {
                    CloseList();
                    html.Append('<').Append(type).Append('>');
                    listType = type;
                }
                var itemText = bullet.Success ? bullet.Groups[1].Value : ordered.Groups[1].Value;
                var task = TaskPattern().Match(itemText);
                if (task.Success)
                {
                    var done = task.Groups[1].Value is "x" or "X";
                    html.Append("<li class=\"md-task\">").Append(done ? "☑ " : "☐ ").Append(Inline(task.Groups[2].Value)).Append("</li>");
                }
                else
                {
                    html.Append("<li>").Append(Inline(itemText)).Append("</li>");
                }
                continue;
            }

            if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                CloseList();
                html.Append("<blockquote>").Append(Inline(trimmed[1..].TrimStart())).Append("</blockquote>");
                continue;
            }

            CloseList();
            paragraph.Add(trimmed);
        }

        if (inCode) html.Append("<pre><code>").Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n'))).Append("</code></pre>");
        FlushParagraph();
        CloseList();
        return html.ToString();
    }

    /// <summary>Inline formatting on a single line. Encodes first, then adds the few tags we allow.</summary>
    internal static string Inline(string text)
    {
        // Placeholder characters are reserved: drop any that come from the input.
        text = ReservedPattern().Replace(text, "");

        // Pull code spans out first so their content is not formatted.
        var codes = new List<string>();
        text = CodeSpanPattern().Replace(text, m =>
        {
            codes.Add(m.Groups[1].Value);
            return $"\u0001{codes.Count - 1}\u0002";
        });

        // Links: extract before encoding so URLs can be validated on their real value.
        var links = new List<(string Text, string Url)>();
        text = LinkPattern().Replace(text, m =>
        {
            var url = m.Groups[2].Value.Trim();
            if (!Links.TryNormalize(url, out var safe) || !url.Contains("://", StringComparison.Ordinal)) return m.Value;
            links.Add((m.Groups[1].Value, safe));
            return $"\u0003{links.Count - 1}\u0004";
        });

        var encoded = WebUtility.HtmlEncode(text);
        // Bare URLs become placeholders too, so emphasis markers inside them are left alone.
        var bare = new List<string>();
        encoded = BareUrlPattern().Replace(encoded, m =>
        {
            var url = WebUtility.HtmlDecode(m.Value);
            if (!Links.TryNormalize(url, out var safe)) return m.Value;
            bare.Add(Anchor(safe, WebUtility.HtmlEncode(url)));
            return $"\u0005{bare.Count - 1}\u0006";
        });
        encoded = BoldPattern().Replace(encoded, "<strong>$1</strong>");
        encoded = StrikePattern().Replace(encoded, "<del>$1</del>");
        encoded = ItalicStarPattern().Replace(encoded, "<em>$1</em>");
        encoded = ItalicUnderscorePattern().Replace(encoded, "$1<em>$2</em>");

        encoded = LinkPlaceholder().Replace(encoded, m =>
        {
            var (label, url) = links[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)];
            return Anchor(url, WebUtility.HtmlEncode(label));
        });
        encoded = BarePlaceholder().Replace(encoded, m => bare[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]);
        encoded = CodePlaceholder().Replace(encoded, m =>
            "<code>" + WebUtility.HtmlEncode(codes[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)]) + "</code>");
        return encoded;
    }

    private static string Anchor(string url, string encodedLabel) =>
        $"<a href=\"{WebUtility.HtmlEncode(url)}\" target=\"_blank\" rel=\"noopener noreferrer nofollow\">{encodedLabel}</a>";

    [GeneratedRegex(@"^(#{1,3})\s+(.+)$")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^[-*+]\s+(.*)$")]
    private static partial Regex BulletPattern();

    [GeneratedRegex(@"^\d{1,9}[.)]\s+(.*)$")]
    private static partial Regex OrderedPattern();

    [GeneratedRegex(@"^\[([ xX])\]\s+(.*)$")]
    private static partial Regex TaskPattern();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex CodeSpanPattern();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"https?://[^\s<]+[^\s<.,;:!?)\]'""]")]
    private static partial Regex BareUrlPattern();

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"~~(.+?)~~")]
    private static partial Regex StrikePattern();

    [GeneratedRegex(@"(?<![*\w])\*(?!\s)(.+?)(?<!\s)\*(?![*\w])")]
    private static partial Regex ItalicStarPattern();

    [GeneratedRegex(@"(^|[^\w])_(?!\s)(.+?)(?<!\s)_(?!\w)")]
    private static partial Regex ItalicUnderscorePattern();

    [GeneratedRegex("\u0003(\\d+)\u0004")]
    private static partial Regex LinkPlaceholder();

    [GeneratedRegex("\u0005(\\d+)\u0006")]
    private static partial Regex BarePlaceholder();

    [GeneratedRegex("[\u0001-\u0006]")]
    private static partial Regex ReservedPattern();

    [GeneratedRegex("\u0001(\\d+)\u0002")]
    private static partial Regex CodePlaceholder();
}
