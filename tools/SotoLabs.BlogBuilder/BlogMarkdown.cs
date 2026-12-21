using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using SotoLabs.Blog.Models;

namespace SotoLabs.BlogBuilder;

/// <summary>What a post's links may point to: the other posts in the content folder and whether they are in this build.</summary>
internal sealed class LinkTargets
{
    /// <summary>Slug → included in this build (false: a draft in a production build).</summary>
    public required IReadOnlyDictionary<string, bool> Slugs { get; init; }

    /// <summary>Post folder (full path) → slug, so a relative link to ../other-post/index.md works.</summary>
    public required IReadOnlyDictionary<string, string> FolderSlugs { get; init; }
}

/// <summary>
/// The one place where blog Markdown is configured and rendered. Posts are rendered at build time, so the
/// app only ships HTML. Safety rules:
/// <list type="bullet">
/// <item>raw HTML is disabled: tags in a post are shown as text, never executed;</item>
/// <item>links may use http, https and mailto; images http and https; anything else (javascript:, data:,
///   vbscript:, file:, protocol-relative //host) fails the build;</item>
/// <item>relative images and files must exist in the post's folder; links to other posts must point at a
///   post in this build.</item>
/// </list>
/// Supported syntax: CommonMark (headings, lists, links, blockquotes, fenced code, images) plus pipe tables,
/// ~~strikethrough~~, task lists, bare URLs and heading anchors.
/// </summary>
internal static partial class BlogMarkdown
{
    public static readonly IReadOnlySet<string> LinkSchemes = new HashSet<string>(["http", "https", "mailto"], StringComparer.OrdinalIgnoreCase);
    public static readonly IReadOnlySet<string> ImageSchemes = new HashSet<string>(["http", "https"], StringComparer.OrdinalIgnoreCase);

    private const int WordsPerMinute = 200;

    public static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .UseTaskLists()
        .UseAutoLinks()
        // Heading ids for #anchors. Not AutoLink: its [Heading] shortcut builds URLs at render time,
        // which would bypass the link checks below.
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub & ~AutoIdentifierOptions.AutoLink)
        .UsePreciseSourceLocation()
        .Build();

    public static string Render(PostSource post, LinkTargets targets, DiagnosticBag diagnostics)
    {
        var document = Markdown.Parse(post.Body, Pipeline);

        foreach (var heading in document.Descendants<HeadingBlock>())
        {
            // The post title is the page's only <h1>; a "# Heading" in the body becomes an <h2>.
            if (heading.Level == 1) heading.Level = 2;
        }

        foreach (var code in document.Descendants<CodeBlock>())
        {
            // Long lines scroll sideways; tabindex lets keyboard users focus the block and scroll it with the arrow keys.
            code.GetAttributes().AddPropertyIfNotExist("tabindex", "0");
        }

        foreach (var node in document.Descendants())
        {
            switch (node)
            {
                case LinkInline link:
                    CheckLink(post, link, targets, diagnostics);
                    break;
                case AutolinkInline autolink:
                    // <https://…> and <someone@example.com>: only the scheme needs checking.
                    if (!autolink.IsEmail) CheckAbsolute(post, autolink.Url, isImage: false, autolink.Line, autolink.Column, diagnostics);
                    break;
            }
        }

        var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.FindExact<Markdig.Renderers.Html.CodeBlockRenderer>()!.OutputAttributesOnPre = true;
        renderer.Render(document);
        return writer.ToString();
    }

    public static int ReadingMinutes(string markdown)
    {
        var words = WordPattern().Count(markdown);
        return Math.Max(1, (int)Math.Ceiling(words / (double)WordsPerMinute));
    }

    private static void CheckLink(PostSource post, LinkInline link, LinkTargets targets, DiagnosticBag diagnostics)
    {
        var line = post.BodyStartLine + link.Line;
        var column = link.Column + 1;
        var what = link.IsImage ? "image" : "link";

        if (link.IsImage)
        {
            var alt = string.Concat(link.Descendants<LiteralInline>().Select(l => l.Content.ToString()))
                      + string.Concat(link.Descendants<CodeInline>().Select(c => c.Content));
            if (string.IsNullOrWhiteSpace(alt))
            {
                diagnostics.Error(post.FilePath, line, column, Codes.AltText,
                    "Images need alt text that describes them, for example ![Architecture diagram](diagram.png).");
            }
            // Below-the-fold images should not delay the page.
            link.GetAttributes().AddPropertyIfNotExist("loading", "lazy");
        }

        var url = link.Url?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"Empty {what} URL.");
            return;
        }
        if (url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) || url.Contains('\\'))
        {
            diagnostics.Error(post.FilePath, line, column, Codes.UnsafeUrl, $"The {what} URL '{Shorten(url)}' contains spaces, control characters or backslashes; use forward slashes and %20 for spaces.");
            return;
        }

        if (url.StartsWith('#'))
        {
            if (link.IsImage) diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, "An image URL cannot be a #fragment.");
            // The site's <base href> is the app root, so "#x" alone would point at the home page.
            else link.Url = BlogPaths.Post(post.Slug!) + url;
            return;
        }
        if (url.StartsWith("//", StringComparison.Ordinal))
        {
            diagnostics.Error(post.FilePath, line, column, Codes.UnsafeUrl, $"Protocol-relative {what} URL '{Shorten(url)}' is not allowed; write https://… instead.");
            return;
        }
        if (SchemePattern().IsMatch(url))
        {
            CheckAbsolute(post, url, link.IsImage, link.Line, link.Column, diagnostics);
            return;
        }

        var (path, suffix) = SplitSuffix(url);
        if (path.StartsWith('/'))
        {
            link.Url = SiteLink(post, path, suffix, link.IsImage, targets, line, column, diagnostics);
            return;
        }
        link.Url = RelativeLink(post, path, suffix, link.IsImage, targets, line, column, diagnostics);
    }

    private static void CheckAbsolute(PostSource post, string url, bool isImage, int bodyLine, int bodyColumn, DiagnosticBag diagnostics)
    {
        var match = SchemePattern().Match(url);
        if (!match.Success) return;
        var scheme = match.Groups[1].Value;
        var allowed = isImage ? ImageSchemes : LinkSchemes;
        if (!allowed.Contains(scheme))
        {
            diagnostics.Error(post.FilePath, post.BodyStartLine + bodyLine, bodyColumn + 1, Codes.UnsafeUrl,
                $"Unsafe or unsupported URL scheme '{scheme}:' in {(isImage ? "image" : "link")} '{Shorten(url)}'. Allowed: {string.Join(", ", allowed.Select(s => s + ":"))}.");
        }
    }

    /// <summary>"/blog/other-post" or "/calculator": made relative to the site's base so it works under /SotoLabs/.</summary>
    private static string SiteLink(PostSource post, string path, string suffix, bool isImage, LinkTargets targets, int line, int column, DiagnosticBag diagnostics)
    {
        var trimmed = path.TrimEnd('/');
        if (!isImage && trimmed.StartsWith("/blog/", StringComparison.Ordinal))
        {
            CheckPostLink(post, trimmed["/blog/".Length..], targets, line, column, diagnostics);
        }
        return path.TrimStart('/') is { Length: > 0 } relative ? relative + suffix : "./" + suffix;
    }

    /// <summary>A file next to the post (image, download) or another post's index.md.</summary>
    private static string RelativeLink(PostSource post, string path, string suffix, bool isImage, LinkTargets targets, int line, int column, DiagnosticBag diagnostics)
    {
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(post.Folder, Uri.UnescapeDataString(path)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or UriFormatException)
        {
            diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"Cannot resolve '{Shorten(path)}': {ex.Message}");
            return path + suffix;
        }

        var folder = Path.TrimEndingDirectorySeparator(post.Folder) + Path.DirectorySeparatorChar;
        if (full.StartsWith(folder, StringComparison.Ordinal) && File.Exists(full))
        {
            var relative = Path.GetRelativePath(post.Folder, full).Replace('\\', '/');
            if (relative == "index.md") return BlogPaths.Post(post.Slug!) + suffix;
            if (relative.Split('/').Any(s => s.StartsWith('.')))
            {
                diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"'{relative}' is a hidden file and is not published.");
            }
            return BlogPaths.AssetFolder(post.Slug!) + "/" + string.Join('/', relative.Split('/').Select(Uri.EscapeDataString)) + suffix;
        }

        if (!isImage)
        {
            // ../2026-12-10-other-post/index.md (or the folder itself): a link to another post.
            var postFolder = Path.GetFileName(full) == "index.md" ? Path.GetDirectoryName(full)! : Path.TrimEndingDirectorySeparator(full);
            if (targets.FolderSlugs.TryGetValue(postFolder, out var slug))
            {
                CheckPostLink(post, slug, targets, line, column, diagnostics);
                return BlogPaths.Post(slug) + suffix;
            }
        }

        var hint = isImage
            ? $"Put the image in the post's folder ({Path.GetFileName(post.Folder)}/) and reference it by file name."
            : "Link other posts as /blog/<slug> and site pages as /<page> (for example /calculator).";
        diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"The {(isImage ? "image" : "link")} target '{Shorten(path)}' was not found. {hint}");
        return path + suffix;
    }

    private static void CheckPostLink(PostSource post, string slug, LinkTargets targets, int line, int column, DiagnosticBag diagnostics)
    {
        if (!targets.Slugs.TryGetValue(slug, out var included))
        {
            diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"Link to unknown post '/blog/{slug}': no post has that slug.");
        }
        else if (!included)
        {
            diagnostics.Error(post.FilePath, line, column, Codes.BrokenLink, $"Link to '/blog/{slug}', which is still a draft and would be a broken link on the published site.");
        }
    }

    private static (string Path, string Suffix) SplitSuffix(string url)
    {
        var cut = url.IndexOfAny(['?', '#']);
        return cut < 0 ? (url, "") : (url[..cut], url[cut..]);
    }

    private static string Shorten(string url) => url.Length <= 80 ? url : url[..77] + "...";

    [GeneratedRegex("^([a-zA-Z][a-zA-Z0-9+.-]*):")]
    private static partial Regex SchemePattern();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’_-]*")]
    private static partial Regex WordPattern();
}
