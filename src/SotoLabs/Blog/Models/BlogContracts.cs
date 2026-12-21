using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SotoLabs.Blog.Models;

// The files in wwwroot/blog-data are written by tools/SotoLabs.BlogBuilder and read by the blog pages.
// This file is compiled into both projects, so the two sides always agree on the format.

/// <summary>blog-data/index.json: every post that is part of this build, newest first.</summary>
public sealed record BlogIndex(IReadOnlyList<BlogPostSummary> Posts, IReadOnlyList<BlogTagCount> Tags);

/// <summary>A post's metadata, as listed on /blog and shown at the top of /blog/{slug}.</summary>
/// <param name="Slug">Permanent URL identifier: the post lives at blog/{Slug}.</param>
/// <param name="Updated">Optional date of the last significant edit.</param>
/// <param name="Draft">Only ever true in a local preview build (BlogIncludeDrafts=true).</param>
public sealed record BlogPostSummary(
    string Slug,
    string Title,
    DateOnly Date,
    DateOnly? Updated,
    string Summary,
    IReadOnlyList<string> Tags,
    int ReadingMinutes,
    bool Draft);

/// <summary>A tag and how many posts in the index carry it.</summary>
public sealed record BlogTagCount(string Name, int Count);

/// <summary>blog-data/posts/{slug}.json: the metadata plus the post body, already rendered to safe HTML at build time.</summary>
public sealed record BlogPostDocument(BlogPostSummary Post, string Html);

/// <summary>Source-generated (trim-safe) JSON metadata for the blog files.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(BlogIndex))]
[JsonSerializable(typeof(BlogPostDocument))]
public sealed partial class BlogJsonContext : JsonSerializerContext;

/// <summary>Slug rules and the URLs the site uses for posts, tags and generated files.</summary>
public static partial class BlogPaths
{
    /// <summary>Folder (relative to the app's base address) that holds the generated blog files.</summary>
    public const string DataFolder = "blog-data";

    public const int MaxSlugLength = 80;

    /// <summary>Lowercase letters and digits in words separated by single hyphens, e.g. "building-a-csv-explorer".</summary>
    public static bool IsValidSlug(string? slug) =>
        !string.IsNullOrEmpty(slug) && slug.Length <= MaxSlugLength && SlugPattern().IsMatch(slug);

    public static string IndexFile => $"{DataFolder}/index.json";

    public static string PostFile(string slug) => $"{DataFolder}/posts/{slug}.json";

    public static string AssetFolder(string slug) => $"{DataFolder}/assets/{slug}";

    /// <summary>Base-relative link to a post (the app's &lt;base href&gt; supplies /SotoLabs/ on GitHub Pages).</summary>
    public static string Post(string slug) => $"blog/{slug}";

    public const string Listing = "blog";

    public static string Tag(string tag) => $"blog?tag={Uri.EscapeDataString(tag)}";

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();
}
