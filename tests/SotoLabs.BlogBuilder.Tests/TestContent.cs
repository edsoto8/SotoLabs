using System.Text.Json;
using SotoLabs.Blog.Models;

namespace SotoLabs.BlogBuilder.Tests;

/// <summary>A throwaway content/blog/posts folder for one test.</summary>
internal sealed class TestContent : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("blog-test-").FullName;

    public string Posts => Path.Combine(Root, "posts");

    public TestContent() => Directory.CreateDirectory(Posts);

    /// <summary>Writes posts/&lt;folder&gt;/index.md and returns its path.</summary>
    public string Post(string folder, string frontMatter, string body = "Hello.")
    {
        var dir = Path.Combine(Posts, folder);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "index.md");
        File.WriteAllText(path, $"---\n{frontMatter.Trim()}\n---\n\n{body}\n");
        return path;
    }

    /// <summary>A valid post; pass extra/override front matter lines and a body.</summary>
    public string ValidPost(string slug, string date = "2026-12-17", string body = "Hello.", bool draft = false, string tags = "[\"Blazor\", \".NET\"]",
        string? title = null, string extra = "") =>
        Post($"{date}-{slug}", $"""
            title: "{title ?? "Post " + slug}"
            slug: "{slug}"
            date: "{date}"
            summary: "Summary of {slug}."
            tags: {tags}
            draft: {(draft ? "true" : "false")}
            {extra}
            """, body);

    public void Asset(string folder, string relative, string contents = "x")
    {
        var path = Path.Combine(Posts, folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    public GenerationResult Generate(bool drafts = false) => BlogGenerator.Generate(Posts, drafts);

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}

internal static class ResultExtensions
{
    public static BlogIndex Index(this GenerationResult result) =>
        JsonSerializer.Deserialize(result.Files["index.json"], BlogJsonContext.Default.BlogIndex)!;

    public static BlogPostDocument Document(this GenerationResult result, string slug) =>
        JsonSerializer.Deserialize(result.Files[$"posts/{slug}.json"], BlogJsonContext.Default.BlogPostDocument)!;

    public static BlogDiagnostic Single(this GenerationResult result, string code)
    {
        var matches = result.Diagnostics.Items.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", result.Diagnostics.Items)}");
        return matches[0];
    }

    public static void AssertNoErrors(this GenerationResult result) =>
        Assert.False(result.Diagnostics.HasErrors, string.Join(Environment.NewLine, result.Diagnostics.Items));
}
