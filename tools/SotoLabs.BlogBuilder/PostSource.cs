using System.Globalization;
using SotoLabs.Blog.Models;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace SotoLabs.BlogBuilder;

/// <summary>One post as read from content/blog/posts/&lt;folder&gt;/index.md.</summary>
internal sealed class PostSource
{
    public required string FilePath { get; init; }

    /// <summary>The post's folder; images and other files in it are published with the post.</summary>
    public string Folder => Path.GetDirectoryName(FilePath)!;

    public string? Title { get; set; }
    public string? Slug { get; set; }
    public DateOnly? Date { get; set; }
    public DateOnly? Updated { get; set; }
    public string? Summary { get; set; }
    public List<string> Tags { get; } = [];
    public bool Draft { get; set; }

    public string Body { get; set; } = "";

    /// <summary>File line (1-based) of the first body line, to report Markdown problems at the right place.</summary>
    public int BodyStartLine { get; set; }

    /// <summary>File line of each front matter key, for errors about its value.</summary>
    public Dictionary<string, (int Line, int Column)> KeyPositions { get; } = new(StringComparer.Ordinal);

    /// <summary>True when the metadata passed validation and the post can be rendered.</summary>
    public bool IsValid { get; set; }

    public (int Line, int Column) PositionOf(string key) => KeyPositions.TryGetValue(key, out var p) ? p : (1, 1);
}

/// <summary>
/// Reads the YAML front matter at the top of a post:
/// <code>
/// ---
/// title: "What I learned building a CSV Explorer in Blazor"
/// slug: "building-a-csv-explorer-in-blazor"
/// date: "2026-12-17"
/// summary: "Notes on parsing pasted CSV, filtering rows, and keeping the UI responsive."
/// tags: ["Blazor", ".NET", "SotoLabs"]
/// draft: true
/// ---
/// </code>
/// Required: title, slug, date, summary. Optional: tags (default none), draft (default false), updated.
/// Unknown keys are errors, so a typo such as <c>drafts: true</c> cannot publish a draft by accident.
/// </summary>
internal static class FrontMatterParser
{
    public static readonly IReadOnlySet<string> KnownKeys =
        new HashSet<string>(["title", "slug", "date", "updated", "summary", "tags", "draft"], StringComparer.Ordinal);

    public const int MaxTagLength = 40;

    public static PostSource Parse(string filePath, string text, DiagnosticBag diagnostics)
    {
        var post = new PostSource { FilePath = filePath };
        var errorsBefore = diagnostics.Errors.Count();

        var lines = text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        if (lines.Length == 0 || lines[0].TrimEnd() != "---")
        {
            diagnostics.Error(filePath, 1, 1, Codes.FrontMatter,
                "A post must start with YAML front matter: a line with ---, the title/slug/date/summary fields, then another ---.");
            return post;
        }

        var close = Array.FindIndex(lines, 1, l => l.TrimEnd() is "---" or "...");
        if (close < 0)
        {
            diagnostics.Error(filePath, 1, 1, Codes.FrontMatter, "The front matter is not closed: add a line with --- after the metadata.");
            return post;
        }

        post.BodyStartLine = close + 2;
        post.Body = string.Join('\n', lines.Skip(close + 1));
        ReadYaml(post, string.Join('\n', lines[1..close]), diagnostics);
        Validate(post, diagnostics);
        post.IsValid = diagnostics.Errors.Count() == errorsBefore;
        return post;
    }

    private static void ReadYaml(PostSource post, string yaml, DiagnosticBag diagnostics)
    {
        var file = post.FilePath;
        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(yaml));
        }
        catch (YamlException ex)
        {
            // Front matter starts on file line 2; YamlDotNet's marks are 1-based.
            var message = ex.InnerException?.Message ?? ex.Message;
            diagnostics.Error(file, (int)ex.Start.Line + 1, (int)ex.Start.Column, Codes.Yaml, $"The front matter is not valid YAML: {message}");
            return;
        }

        if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
        {
            var line = stream.Documents.Count == 0 ? 2 : (int)stream.Documents[0].RootNode.Start.Line + 1;
            diagnostics.Error(file, line, 1, Codes.Yaml, "The front matter must be a list of key: value pairs (title, slug, date, summary, tags, draft).");
            return;
        }

        foreach (var (keyNode, value) in root.Children)
        {
            var at = ((int)keyNode.Start.Line + 1, (int)keyNode.Start.Column);
            if (keyNode is not YamlScalarNode { Value: { } key })
            {
                diagnostics.Error(file, at.Item1, at.Item2, Codes.Yaml, "Front matter keys must be plain names such as title or slug.");
                continue;
            }
            if (!KnownKeys.Contains(key))
            {
                var hint = KnownKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase) || string.Equals(k + "s", key, StringComparison.OrdinalIgnoreCase) || string.Equals(k, key + "s", StringComparison.OrdinalIgnoreCase));
                diagnostics.Error(file, at.Item1, at.Item2, Codes.UnknownKey,
                    $"Unknown front matter key '{key}'." + (hint is null ? "" : $" Did you mean '{hint}'?") +
                    $" Allowed keys: {string.Join(", ", KnownKeys)}.");
                continue;
            }
            post.KeyPositions[key] = at;
            ReadValue(post, key, value, at, diagnostics);
        }
    }

    private static void ReadValue(PostSource post, string key, YamlNode node, (int Line, int Column) at, DiagnosticBag diagnostics)
    {
        var file = post.FilePath;
        if (key == "tags")
        {
            if (IsNull(node)) return;
            if (node is not YamlSequenceNode list)
            {
                diagnostics.Error(file, at.Line, at.Column, Codes.Tags, "tags must be a list, for example: tags: [\"Blazor\", \".NET\"]");
                return;
            }
            foreach (var item in list.Children)
            {
                if (item is not YamlScalarNode { Value: { } tag })
                {
                    diagnostics.Error(file, (int)item.Start.Line + 1, (int)item.Start.Column, Codes.Tags, "Each tag must be a single text value.");
                    continue;
                }
                post.Tags.Add(tag.Trim());
            }
            return;
        }

        if (node is not YamlScalarNode scalar)
        {
            diagnostics.Error(file, at.Line, at.Column, Codes.Value, $"'{key}' must be a single value, not a list or a nested map.");
            return;
        }
        if (IsNull(scalar)) return; // reported as missing (if required) by Validate

        var value = scalar.Value!.Trim();
        switch (key)
        {
            case "title": post.Title = value; break;
            case "slug": post.Slug = value; break;
            case "summary": post.Summary = value; break;
            case "date": post.Date = ParseDate(post, key, value, at, diagnostics); break;
            case "updated": post.Updated = ParseDate(post, key, value, at, diagnostics); break;
            case "draft":
                if (bool.TryParse(value, out var draft)) post.Draft = draft;
                else diagnostics.Error(file, at.Line, at.Column, Codes.Value, $"draft must be true or false, not '{value}'.");
                break;
        }
    }

    private static bool IsNull(YamlNode node) =>
        node is YamlScalarNode { Style: ScalarStyle.Plain or ScalarStyle.Any } s && (string.IsNullOrEmpty(s.Value) || s.Value is "~" or "null" or "Null" or "NULL");

    private static DateOnly? ParseDate(PostSource post, string key, string value, (int Line, int Column) at, DiagnosticBag diagnostics)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
        diagnostics.Error(post.FilePath, at.Line, at.Column, Codes.Date, $"{key} must be a real calendar date written as YYYY-MM-DD (for example \"2026-12-17\"), not '{value}'.");
        return null;
    }

    private static void Validate(PostSource post, DiagnosticBag diagnostics)
    {
        var file = post.FilePath;
        void Missing(string key, string example) =>
            diagnostics.Error(file, 1, 1, Codes.Required, $"Missing required front matter field '{key}' (for example {key}: {example}).");

        if (string.IsNullOrWhiteSpace(post.Title) && !post.KeyPositions.ContainsKey("title")) Missing("title", "\"What I learned this week\"");
        else if (string.IsNullOrWhiteSpace(post.Title)) Empty("title");

        if (post.Slug is null) Missing("slug", "\"what-i-learned-this-week\"");
        else if (!BlogPaths.IsValidSlug(post.Slug))
        {
            var (line, column) = post.PositionOf("slug");
            var suggestion = Slugs.FromTitle(post.Slug);
            diagnostics.Error(file, line, column, Codes.Slug,
                $"Invalid slug '{post.Slug}': use lowercase letters, digits and single hyphens, at most {BlogPaths.MaxSlugLength} characters" +
                (BlogPaths.IsValidSlug(suggestion) ? $" (for example \"{suggestion}\")." : "."));
        }

        if (post.Date is null && !post.KeyPositions.ContainsKey("date")) Missing("date", "\"2026-12-17\"");
        else if (post.Date is null && !diagnostics.Errors.Any(d => d.File == file && d.Code == Codes.Date)) Empty("date");

        if (post is { Date: { } date, Updated: { } updated } && updated < date)
        {
            var (line, column) = post.PositionOf("updated");
            diagnostics.Error(file, line, column, Codes.Date, $"updated ({updated:yyyy-MM-dd}) is earlier than the post's date ({date:yyyy-MM-dd}).");
        }

        if (post.Summary is null && !post.KeyPositions.ContainsKey("summary")) Missing("summary", "\"One or two sentences for the blog listing.\"");
        else if (string.IsNullOrWhiteSpace(post.Summary)) Empty("summary");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in post.Tags)
        {
            var (line, column) = post.PositionOf("tags");
            if (tag.Length == 0) diagnostics.Error(file, line, column, Codes.Tags, "Tags cannot be empty.");
            else if (tag.Length > MaxTagLength) diagnostics.Error(file, line, column, Codes.Tags, $"Tag '{tag}' is longer than {MaxTagLength} characters.");
            else if (!seen.Add(tag)) diagnostics.Error(file, line, column, Codes.Tags, $"Tag '{tag}' is listed twice.");
        }

        if (!post.Draft)
        {
            foreach (var (key, value) in new[] { ("title", post.Title), ("summary", post.Summary) })
            {
                if (value is not null && value.StartsWith("TODO", StringComparison.OrdinalIgnoreCase))
                {
                    var (line, column) = post.PositionOf(key);
                    diagnostics.Error(file, line, column, Codes.Placeholder, $"The {key} still has the template's TODO placeholder; write it before publishing (or keep draft: true).");
                }
            }
        }

        void Empty(string key)
        {
            var (line, column) = post.PositionOf(key);
            diagnostics.Error(file, line, column, Codes.Required, $"'{key}' cannot be empty.");
        }
    }
}
