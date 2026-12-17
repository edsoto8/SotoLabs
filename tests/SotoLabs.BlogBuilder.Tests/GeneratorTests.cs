namespace SotoLabs.BlogBuilder.Tests;

public class GeneratorTests
{
    [Fact]
    public void Published_post_is_indexed_and_rendered()
    {
        using var content = new TestContent();
        content.ValidPost("first-post", body: "## Hi\n\nSome *text*.");

        var result = content.Generate();

        result.AssertNoErrors();
        var post = Assert.Single(result.Index().Posts);
        Assert.Equal("first-post", post.Slug);
        Assert.Equal("Post first-post", post.Title);
        Assert.Equal(new DateOnly(2026, 12, 17), post.Date);
        Assert.Equal("Summary of first-post.", post.Summary);
        Assert.Equal(["Blazor", ".NET"], post.Tags);
        Assert.False(post.Draft);
        Assert.Equal(1, post.ReadingMinutes);
        Assert.Contains("<h2 id=\"hi\">Hi</h2>", result.Document("first-post").Html);
        Assert.Contains("<em>text</em>", result.Document("first-post").Html);
    }

    [Fact]
    public void Tags_and_updated_are_optional()
    {
        using var content = new TestContent();
        content.Post("p", """
            title: Plain values work too
            slug: plain
            date: 2026-12-17
            summary: No quotes needed.
            """);

        var result = content.Generate();

        result.AssertNoErrors();
        var post = Assert.Single(result.Index().Posts);
        Assert.Empty(post.Tags);
        Assert.Null(post.Updated);
        Assert.Empty(result.Index().Tags);
    }

    [Fact]
    public void Drafts_and_their_assets_are_left_out_of_a_production_build()
    {
        using var content = new TestContent();
        content.ValidPost("published");
        content.ValidPost("secret-draft", draft: true, body: "![Diagram](diagram.png)");
        content.Asset("2026-12-17-secret-draft", "diagram.png");
        content.Asset("2026-12-17-published", "photo.jpg");

        var result = content.Generate();

        result.AssertNoErrors();
        Assert.Equal(["published"], result.Index().Posts.Select(p => p.Slug));
        Assert.Equal(1, result.DraftsSkipped);
        Assert.DoesNotContain(result.Files.Keys, k => k.Contains("secret-draft"));
        Assert.Contains("assets/published/photo.jpg", result.Files.Keys);
        Assert.DoesNotContain(result.Files.Values, bytes => System.Text.Encoding.UTF8.GetString(bytes).Contains("secret-draft"));
    }

    [Fact]
    public void Draft_preview_build_includes_and_marks_drafts()
    {
        using var content = new TestContent();
        content.ValidPost("published");
        content.ValidPost("secret-draft", draft: true, body: "![Diagram](diagram.png)");
        content.Asset("2026-12-17-secret-draft", "diagram.png");

        var result = content.Generate(drafts: true);

        result.AssertNoErrors();
        Assert.Equal(["published", "secret-draft"], result.Index().Posts.Select(p => p.Slug));
        Assert.True(result.Index().Posts.Single(p => p.Slug == "secret-draft").Draft);
        Assert.Contains("assets/secret-draft/diagram.png", result.Files.Keys);
    }

    [Fact]
    public void Posts_are_sorted_newest_first_with_ties_ordered_by_slug()
    {
        using var content = new TestContent();
        // Folder names deliberately disagree with the expected order.
        content.Post("a", "title: T\nslug: zebra\ndate: 2026-12-10\nsummary: S");
        content.Post("b", "title: T\nslug: beta\ndate: 2026-12-17\nsummary: S");
        content.Post("c", "title: T\nslug: alpha\ndate: 2026-12-17\nsummary: S");
        content.Post("d", "title: T\nslug: older\ndate: 2025-01-01\nsummary: S");

        var result = content.Generate();

        result.AssertNoErrors();
        Assert.Equal(["alpha", "beta", "zebra", "older"], result.Index().Posts.Select(p => p.Slug));
    }

    [Fact]
    public void Tag_counts_cover_published_posts_only()
    {
        using var content = new TestContent();
        content.ValidPost("one", tags: "[\"Blazor\", \"AI\"]");
        content.ValidPost("two", date: "2026-12-10", tags: "[\"Blazor\"]");
        content.ValidPost("draft", draft: true, tags: "[\"Secret\"]");

        var result = content.Generate();

        Assert.Equal([("AI", 1), ("Blazor", 2)], result.Index().Tags.Select(t => (t.Name, t.Count)));
    }

    [Fact]
    public void Empty_or_missing_content_folder_is_an_empty_blog()
    {
        using var content = new TestContent();
        Assert.Empty(content.Generate().Index().Posts);

        var missing = BlogGenerator.Generate(Path.Combine(content.Root, "nope"), includeDrafts: false);
        missing.AssertNoErrors();
        Assert.Empty(missing.Index().Posts);
    }

    [Fact]
    public void Duplicate_slug_fails_and_names_both_files()
    {
        using var content = new TestContent();
        var first = content.Post("2026-12-01-a", "title: A\nslug: same-slug\ndate: 2026-12-01\nsummary: S");
        // A draft collides too: it would break the published post when it goes live.
        var second = content.Post("2026-12-17-b", "title: B\nslug: same-slug\ndate: 2026-12-17\nsummary: S\ndraft: true");

        var result = content.Generate();

        var error = result.Single(Codes.DuplicateSlug);
        Assert.Equal(second, error.File);
        Assert.Equal(3, error.Line);
        Assert.Contains("same-slug", error.Message);
        Assert.Contains("2026-12-01-a/index.md", error.Message);
        Assert.Empty(result.Files);
    }

    [Fact]
    public void Tag_spelled_two_ways_fails()
    {
        using var content = new TestContent();
        content.ValidPost("one", tags: "[\"Blazor\"]");
        content.ValidPost("two", date: "2026-12-18", tags: "[\"blazor\"]");

        var error = content.Generate().Single(Codes.Tags);
        Assert.Contains("'blazor'", error.Message);
        Assert.Contains("'Blazor'", error.Message);
    }

    [Fact]
    public void Loose_markdown_file_must_move_into_a_folder()
    {
        using var content = new TestContent();
        File.WriteAllText(Path.Combine(content.Posts, "my-post.md"), "---\ntitle: x\n---\n");

        var error = content.Generate().Single(Codes.Layout);
        Assert.EndsWith("my-post.md", error.File);
        Assert.Contains("my-post/index.md", error.Message);
    }

    [Fact]
    public void Folder_without_index_md_fails()
    {
        using var content = new TestContent();
        content.Asset("orphan", "picture.png");

        var error = content.Generate().Single(Codes.Layout);
        Assert.EndsWith("orphan", error.File);
    }

    [Fact]
    public void A_broken_draft_does_not_block_a_production_build_but_its_metadata_must_be_valid()
    {
        using var content = new TestContent();
        content.ValidPost("live");
        // Body problems in a draft only surface in preview builds...
        content.ValidPost("wip", draft: true, body: "![Not drawn yet](todo.png)");
        content.Generate().AssertNoErrors();
        Assert.Equal(Codes.BrokenLink, Assert.Single(content.Generate(drafts: true).Diagnostics.Errors).Code);

        // ...but malformed metadata fails every build.
        content.Post("2026-12-17-wip", "title: WIP\nslug: Not A Slug\ndate: 2026-12-17\nsummary: S\ndraft: true");
        content.Generate().Single(Codes.Slug);
    }

    [Fact]
    public void Diagnostics_use_msbuild_canonical_format()
    {
        var diagnostic = new BlogDiagnostic(Severity.Error, "/repo/content/blog/posts/x/index.md", 3, 7, Codes.Slug, "Bad slug.");
        Assert.Equal("content/blog/posts/x/index.md(3,7): error BLOG006: Bad slug.", diagnostic.Format("/repo"));
        Assert.Equal("x: warning BLOG015: Soon.", (diagnostic with { File = "x", Line = 0, Severity = Severity.Warning, Code = Codes.FutureDate, Message = "Soon." }).Format());
    }

    [Fact]
    public void Future_dated_post_gets_a_warning_not_an_error()
    {
        using var content = new TestContent();
        content.ValidPost("later", date: "2027-01-05");

        var result = BlogGenerator.Generate(content.Posts, includeDrafts: false, today: new DateOnly(2026, 12, 17));

        result.AssertNoErrors();
        Assert.Equal(Severity.Warning, result.Single(Codes.FutureDate).Severity);
        Assert.Single(result.Index().Posts);
    }
}
