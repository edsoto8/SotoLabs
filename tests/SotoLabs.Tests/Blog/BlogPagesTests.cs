using System.Net;
using System.Text.Json;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Blog.Models;
using SotoLabs.Blog.Pages;
using SotoLabs.Blog.Services;

namespace SotoLabs.Tests.Blog;

/// <summary>The blog pages against a fake blog-data folder served over HttpClient.</summary>
public class BlogPagesTests : BunitContext
{
    private readonly Dictionary<string, (HttpStatusCode Status, string Body)> files = new(StringComparer.Ordinal);

    public BlogPagesTests()
    {
        var http = new HttpClient(new FakeHandler(files)) { BaseAddress = new Uri("https://example.test/SotoLabs/") };
        Services.AddSingleton(new BlogService(http));
    }

    private static BlogPostSummary Post(string slug, string date, string[] tags, bool draft = false, string? updated = null) =>
        new(slug, $"Title {slug}", DateOnly.Parse(date), updated is null ? null : DateOnly.Parse(updated), $"Summary {slug}", tags, 2, draft);

    private void Index(params BlogPostSummary[] posts)
    {
        var tags = posts.SelectMany(p => p.Tags).GroupBy(t => t).Select(g => new BlogTagCount(g.Key, g.Count())).OrderBy(t => t.Name).ToArray();
        files["blog-data/index.json"] = (HttpStatusCode.OK, JsonSerializer.Serialize(new BlogIndex(posts, tags), BlogJsonContext.Default.BlogIndex));
    }

    private void Document(BlogPostSummary post, string html) =>
        files[$"blog-data/posts/{post.Slug}.json"] = (HttpStatusCode.OK, JsonSerializer.Serialize(new BlogPostDocument(post, html), BlogJsonContext.Default.BlogPostDocument));

    private IRenderedComponent<BlogIndexPage> RenderIndex(string? tag = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(tag is null ? "blog" : $"blog?tag={Uri.EscapeDataString(tag)}");
        var cut = Render<BlogIndexPage>();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".blog-status")));
        return cut;
    }

    [Fact]
    public void Lists_posts_with_title_date_summary_and_tags()
    {
        Index(Post("newer", "2026-12-17", ["Blazor", ".NET"], updated: "2026-12-20"), Post("older", "2026-12-10", ["AI"]));

        var cut = RenderIndex();

        var cards = cut.FindAll(".post-card");
        Assert.Equal(2, cards.Count);
        var first = cards[0];
        Assert.Equal("Title newer", first.QuerySelector("h2 a")!.TextContent);
        Assert.Equal("blog/newer", first.QuerySelector("h2 a")!.GetAttribute("href"));
        Assert.Equal("2026-12-17", first.QuerySelector("time")!.GetAttribute("datetime"));
        Assert.Equal("December 17, 2026", first.QuerySelector("time")!.TextContent);
        Assert.Contains("Updated December 20, 2026", first.TextContent);
        Assert.Equal("Summary newer", first.QuerySelector(".post-summary")!.TextContent);
        Assert.Equal(["Blazor", ".NET"], first.QuerySelectorAll(".blog-tag").Select(t => t.TextContent));
        Assert.Equal("blog?tag=.NET", first.QuerySelectorAll(".blog-tag")[1].GetAttribute("href"));
        Assert.Empty(cut.FindAll(".draft-badge"));
    }

    [Fact]
    public void Tag_filter_shows_matching_posts_case_insensitively()
    {
        Index(Post("a", "2026-12-17", ["Blazor"]), Post("b", "2026-12-10", ["AI"]), Post("c", "2026-12-03", ["Blazor", "AI"]));

        var cut = RenderIndex("blazor");

        Assert.Equal(["Title a", "Title c"], cut.FindAll(".post-title a").Select(a => a.TextContent));
        Assert.Contains("2 posts tagged Blazor", cut.Find(".filter-status").TextContent);
        var current = cut.Find(".filter-tag[aria-current=page]");
        Assert.StartsWith("Blazor", current.TextContent.Trim());
        Assert.Equal("blog?tag=Blazor", current.GetAttribute("href"));
    }

    [Fact]
    public void All_filter_is_current_without_a_tag()
    {
        Index(Post("a", "2026-12-17", ["Blazor"]));
        var cut = RenderIndex();
        Assert.Equal("blog", cut.Find(".filter-tag[aria-current=page]").GetAttribute("href"));
        Assert.Empty(cut.FindAll(".filter-status"));
    }

    [Fact]
    public void Unknown_tag_shows_an_empty_state_with_a_way_back()
    {
        Index(Post("a", "2026-12-17", ["Blazor"]));
        var cut = RenderIndex("Rust");
        Assert.Empty(cut.FindAll(".post-card"));
        Assert.Contains("No posts are tagged “Rust”", cut.Find(".blog-empty").TextContent);
        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "blog" && a.TextContent.Contains("Show all posts"));
    }

    [Fact]
    public void No_posts_shows_the_empty_state()
    {
        Index();
        var cut = RenderIndex();
        Assert.Contains("No posts yet", cut.Find(".blog-empty").TextContent);
        Assert.Empty(cut.FindAll(".tag-filter"));
    }

    [Fact]
    public void Missing_index_shows_an_error_with_retry()
    {
        var cut = RenderIndex();
        Assert.Contains("could not be loaded", cut.Find("[role=alert]").TextContent);

        Index(Post("a", "2026-12-17", []));
        cut.Find("[role=alert] button").Click();
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".post-card")));
    }

    [Fact]
    public void Draft_preview_posts_are_badged()
    {
        Index(Post("wip", "2026-12-17", [], draft: true));
        var cut = RenderIndex();
        Assert.Equal("Draft", cut.Find(".draft-badge").TextContent);
    }

    [Fact]
    public void Post_page_shows_metadata_body_and_back_link()
    {
        var post = Post("hello", "2026-12-17", ["Blazor"]);
        Document(post, "<h2 id=\"x\">Section</h2><p>Body <strong>text</strong></p>");

        var cut = Render<BlogPostPage>(p => p.Add(x => x.Slug, "hello"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("article.blog-post")));

        Assert.Equal("Title hello", cut.Find("h1").TextContent);
        Assert.Equal("December 17, 2026", cut.Find(".post-meta time").TextContent);
        Assert.Equal("blog?tag=Blazor", cut.Find(".blog-tag").GetAttribute("href"));
        Assert.Equal("Section", cut.Find(".post-body h2").TextContent);
        Assert.Equal("text", cut.Find(".post-body strong").TextContent);
        Assert.All(cut.FindAll(".blog-back a, .post-footer a"), a => Assert.Equal("blog", a.GetAttribute("href")));
    }

    [Fact]
    public void Uppercase_slug_in_the_url_still_finds_the_post()
    {
        Document(Post("hello", "2026-12-17", []), "<p>Hi</p>");
        var cut = Render<BlogPostPage>(p => p.Add(x => x.Slug, "Hello"));
        cut.WaitForAssertion(() => Assert.Equal("Title hello", cut.Find("h1").TextContent));
    }

    [Theory]
    [InlineData("does-not-exist")]
    [InlineData("..%2Findex")]
    [InlineData("Not A Slug")]
    public void Unknown_or_malformed_slug_shows_not_found(string slug)
    {
        var cut = Render<BlogPostPage>(p => p.Add(x => x.Slug, slug));
        cut.WaitForAssertion(() => Assert.Equal("Post not found", cut.Find("h1").TextContent));
        Assert.Contains(cut.FindAll("a"), a => a.GetAttribute("href") == "blog");
    }

    [Fact]
    public void Navigating_to_another_post_loads_it()
    {
        Document(Post("one", "2026-12-17", []), "<p>One</p>");
        Document(Post("two", "2026-12-10", []), "<p>Two</p>");
        var cut = Render<BlogPostPage>(p => p.Add(x => x.Slug, "one"));
        cut.WaitForAssertion(() => Assert.Equal("Title one", cut.Find("h1").TextContent));

        cut.Render(p => p.Add(x => x.Slug, "two"));
        cut.WaitForAssertion(() => Assert.Equal("Two", cut.Find(".post-body p").TextContent));
    }

    [Fact]
    public void Filter_helper_matches_tags_ignoring_case()
    {
        var index = new BlogIndex([Post("a", "2026-12-17", ["AI"]), Post("b", "2026-12-10", ["Blazor"])], []);
        Assert.Equal(2, BlogService.Filter(index, null).Count);
        Assert.Equal(2, BlogService.Filter(index, " ").Count);
        Assert.Equal("a", Assert.Single(BlogService.Filter(index, "ai")).Slug);
    }

    private sealed class FakeHandler(Dictionary<string, (HttpStatusCode Status, string Body)> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath["/SotoLabs/".Length..];
            // Like GitHub Pages: a missing file is 404.html with a 404 status.
            var (status, body) = files.TryGetValue(path, out var file) ? file : (HttpStatusCode.NotFound, "<!DOCTYPE html><html></html>");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
