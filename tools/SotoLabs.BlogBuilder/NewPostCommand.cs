using System.Globalization;
using SotoLabs.Blog.Models;

namespace SotoLabs.BlogBuilder;

/// <summary>
/// Creates content/blog/posts/&lt;date&gt;-&lt;slug&gt;/index.md from the weekly template, as a draft.
/// Placeholders in the template: {{title}}, {{slug}}, {{date}}, {{tags}}.
/// </summary>
internal static class NewPostCommand
{
    public sealed record Options(string Title, string? Slug, DateOnly Date, IReadOnlyList<string> Tags, string ContentDirectory, string TemplatePath);

    /// <returns>The created file, or null (with a message on <paramref name="error"/>) if nothing was created.</returns>
    public static string? Run(Options options, TextWriter error)
    {
        var slug = options.Slug ?? Slugs.FromTitle(options.Title);
        if (!BlogPaths.IsValidSlug(slug))
        {
            error.WriteLine($"error: '{slug}' is not a valid slug; pass --slug with lowercase words separated by hyphens.");
            return null;
        }
        if (!File.Exists(options.TemplatePath))
        {
            error.WriteLine($"error: template not found: {options.TemplatePath}");
            return null;
        }

        var existing = BlogGenerator.LoadPosts(options.ContentDirectory, new DiagnosticBag()).FirstOrDefault(p => p.Slug == slug);
        if (existing is not null)
        {
            error.WriteLine($"error: the slug '{slug}' is already used by {existing.FilePath}; pass a different --slug.");
            return null;
        }

        var folder = Path.Combine(options.ContentDirectory, $"{options.Date:yyyy-MM-dd}-{slug}");
        if (Directory.Exists(folder))
        {
            error.WriteLine($"error: {folder} already exists.");
            return null;
        }

        var tags = "[" + string.Join(", ", options.Tags.Select(t => Quote(t))) + "]";
        var text = File.ReadAllText(options.TemplatePath)
            .Replace("{{title}}", Escape(options.Title), StringComparison.Ordinal)
            .Replace("{{slug}}", slug, StringComparison.Ordinal)
            .Replace("{{date}}", options.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{{tags}}", tags, StringComparison.Ordinal);

        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, BlogGenerator.PostFileName);
        File.WriteAllText(file, text);
        return file;
    }

    private static string Quote(string value) => "\"" + Escape(value) + "\"";

    /// <summary>Escapes a value for a double-quoted YAML string.</summary>
    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
