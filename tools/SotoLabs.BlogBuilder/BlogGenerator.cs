using System.Text.Json;
using SotoLabs.Blog.Models;

namespace SotoLabs.BlogBuilder;

/// <summary>The outcome of a generation run: problems found and, if there were none, the files to write.</summary>
internal sealed class GenerationResult
{
    public required DiagnosticBag Diagnostics { get; init; }

    /// <summary>Output-relative path ("index.json", "posts/x.json", "assets/x/diagram.png") → contents.</summary>
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public List<PostSource> Posts { get; } = [];

    public List<BlogPostSummary> Included { get; } = [];

    public int DraftsSkipped { get; set; }
}

/// <summary>
/// Turns content/blog/posts into the files the blog pages read. Layout of the content folder:
/// <code>
/// content/blog/posts/
///   2026-12-17-building-a-csv-explorer-in-blazor/   (folder name is free; the date prefix keeps them in order)
///     index.md                                       (front matter + Markdown)
///     diagram.png                                    (optional assets, published only with the post)
/// </code>
/// The front matter of every post, drafts included, is validated, so duplicate slugs are caught before a
/// draft is published. Bodies (links, images) are checked for the posts in this build.
/// </summary>
internal static class BlogGenerator
{
    public const string PostFileName = "index.md";

    public static GenerationResult Generate(string contentDirectory, bool includeDrafts, DateOnly? today = null)
    {
        var result = new GenerationResult { Diagnostics = new DiagnosticBag() };
        var diagnostics = result.Diagnostics;
        contentDirectory = Path.GetFullPath(contentDirectory);

        result.Posts.AddRange(LoadPosts(contentDirectory, diagnostics));
        CheckDuplicateSlugs(result.Posts, diagnostics);
        CheckTagSpelling(result.Posts, diagnostics);

        var valid = result.Posts.Where(p => p.IsValid).ToList();
        var targets = new LinkTargets
        {
            Slugs = valid.GroupBy(p => p.Slug!).ToDictionary(g => g.Key, g => g.Any(p => includeDrafts || !p.Draft), StringComparer.Ordinal),
            FolderSlugs = valid.ToDictionary(p => Path.TrimEndingDirectorySeparator(p.Folder), p => p.Slug!, StringComparer.Ordinal),
        };

        var documents = new List<BlogPostDocument>();
        foreach (var post in valid)
        {
            if (post.Draft && !includeDrafts)
            {
                result.DraftsSkipped++;
                continue;
            }

            if (!post.Draft && today is { } now && post.Date > now)
            {
                var (line, column) = post.PositionOf("date");
                diagnostics.Warning(post.FilePath, line, column, Codes.FutureDate,
                    $"The post is dated {post.Date:yyyy-MM-dd}, which is in the future; it is published (and sorted) by that date now.");
            }

            var html = BlogMarkdown.Render(post, targets, diagnostics);
            var summary = new BlogPostSummary(post.Slug!, post.Title!, post.Date!.Value, post.Updated, post.Summary!,
                post.Tags.ToArray(), BlogMarkdown.ReadingMinutes(post.Body), post.Draft);
            documents.Add(new BlogPostDocument(summary, html));
            AddAssets(result, post);
        }

        if (diagnostics.HasErrors)
        {
            result.Files.Clear();
            return result;
        }

        // Newest first; posts on the same day are ordered by slug so every build lists them identically.
        documents.Sort((a, b) => b.Post.Date.CompareTo(a.Post.Date) is var byDate and not 0
            ? byDate
            : string.CompareOrdinal(a.Post.Slug, b.Post.Slug));

        foreach (var document in documents)
        {
            result.Included.Add(document.Post);
            result.Files[$"posts/{document.Post.Slug}.json"] = JsonSerializer.SerializeToUtf8Bytes(document, BlogJsonContext.Default.BlogPostDocument);
        }

        var tags = result.Included.SelectMany(p => p.Tags)
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BlogTagCount(g.First(), g.Count()))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();
        result.Files["index.json"] = JsonSerializer.SerializeToUtf8Bytes(new BlogIndex(result.Included, tags), BlogJsonContext.Default.BlogIndex);
        return result;
    }

    internal static IEnumerable<PostSource> LoadPosts(string contentDirectory, DiagnosticBag diagnostics)
    {
        // No content folder (for example, every post deleted): an empty blog, not an error.
        if (!Directory.Exists(contentDirectory)) yield break;

        foreach (var file in Directory.EnumerateFiles(contentDirectory).Order(StringComparer.Ordinal))
        {
            if (Path.GetExtension(file).Equals(".md", StringComparison.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                diagnostics.Error(file, 0, 0, Codes.Layout, $"Each post needs its own folder: move this file to {name}/{PostFileName}.");
            }
        }

        foreach (var folder in Directory.EnumerateDirectories(contentDirectory).Order(StringComparer.Ordinal))
        {
            if (Path.GetFileName(folder).StartsWith('.')) continue;
            var file = Path.Combine(folder, PostFileName);
            if (!File.Exists(file))
            {
                diagnostics.Error(folder, 0, 0, Codes.Layout, $"This post folder has no {PostFileName}. Each post is <folder>/{PostFileName}; remove the folder if it is not a post.");
                continue;
            }
            yield return FrontMatterParser.Parse(file, File.ReadAllText(file), diagnostics);
        }
    }

    private static void CheckDuplicateSlugs(IEnumerable<PostSource> posts, DiagnosticBag diagnostics)
    {
        foreach (var group in posts.Where(p => p.Slug is not null).GroupBy(p => p.Slug!, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            var first = group.First();
            foreach (var duplicate in group.Skip(1))
            {
                var (line, column) = duplicate.PositionOf("slug");
                diagnostics.Error(duplicate.FilePath, line, column, Codes.DuplicateSlug,
                    $"Duplicate slug '{group.Key}': it is already used by {Display(first.FilePath)}. Slugs are permanent URLs and must be unique (drafts included).");
                duplicate.IsValid = false;
            }
        }
    }

    /// <summary>"blazor" on one post and "Blazor" on another would split the tag filter, so spellings must match.</summary>
    private static void CheckTagSpelling(IEnumerable<PostSource> posts, DiagnosticBag diagnostics)
    {
        var firstSpelling = new Dictionary<string, (string Tag, PostSource Post)>(StringComparer.OrdinalIgnoreCase);
        foreach (var post in posts)
        {
            // Repeats within one post are reported by the front matter checks.
            foreach (var tag in post.Tags.Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!firstSpelling.TryGetValue(tag, out var seen))
                {
                    firstSpelling[tag] = (tag, post);
                }
                else if (seen.Tag != tag)
                {
                    var (line, column) = post.PositionOf("tags");
                    diagnostics.Error(post.FilePath, line, column, Codes.Tags,
                        $"Tag '{tag}' is spelled '{seen.Tag}' in {Display(seen.Post.FilePath)}; use one spelling so the tag filter groups them.");
                    post.IsValid = false;
                }
            }
        }
    }

    private static void AddAssets(GenerationResult result, PostSource post)
    {
        foreach (var file in Directory.EnumerateFiles(post.Folder, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(post.Folder, file).Replace('\\', '/');
            if (relative == PostFileName || relative.Split('/').Any(s => s.StartsWith('.'))) continue;
            result.Files[$"assets/{post.Slug}/{relative}"] = File.ReadAllBytes(file);
        }
    }

    private static string Display(string path)
    {
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, path);
        return (relative.StartsWith("..", StringComparison.Ordinal) ? path : relative).Replace('\\', '/');
    }
}
