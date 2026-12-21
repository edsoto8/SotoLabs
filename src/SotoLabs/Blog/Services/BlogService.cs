using System.Net;
using System.Net.Http.Json;
using SotoLabs.Blog.Models;

namespace SotoLabs.Blog.Services;

/// <summary>
/// Reads the blog files generated at build time (wwwroot/blog-data, see tools/SotoLabs.BlogBuilder).
/// Paths are relative to the app's base address, so they work at / locally and at /SotoLabs/ on GitHub Pages.
/// </summary>
public sealed class BlogService(HttpClient http)
{
    private Task<BlogIndex>? index;

    /// <summary>Every post in this build, newest first. Loaded once per visit; a failed load is retried next time.</summary>
    public Task<BlogIndex> GetIndexAsync()
    {
        if (index is null || index.IsFaulted || index.IsCanceled) index = LoadIndexAsync();
        return index;
    }

    /// <summary>The post with this slug, or null if there is none (an unknown or unpublished slug).</summary>
    public async Task<BlogPostDocument?> GetPostAsync(string slug)
    {
        // Only well-formed slugs become requests, so a URL can never point the app at another file.
        if (!BlogPaths.IsValidSlug(slug)) return null;
        using var response = await http.GetAsync(BlogPaths.PostFile(slug));
        // GitHub Pages answers a missing file with 404.html and a 404 status.
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(BlogJsonContext.Default.BlogPostDocument);
    }

    private async Task<BlogIndex> LoadIndexAsync() =>
        await http.GetFromJsonAsync(BlogPaths.IndexFile, BlogJsonContext.Default.BlogIndex)
        ?? new BlogIndex([], []);

    /// <summary>Posts carrying <paramref name="tag"/> (case-insensitive), or all posts when no tag is given.</summary>
    public static IReadOnlyList<BlogPostSummary> Filter(BlogIndex index, string? tag) =>
        string.IsNullOrWhiteSpace(tag)
            ? index.Posts
            : index.Posts.Where(p => p.Tags.Contains(tag.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
}
