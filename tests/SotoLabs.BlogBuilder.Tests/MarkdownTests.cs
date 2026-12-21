namespace SotoLabs.BlogBuilder.Tests;

public class MarkdownTests
{
    private static GenerationResult Render(string body, Action<TestContent>? setup = null, bool drafts = false)
    {
        using var content = new TestContent();
        content.ValidPost("post", body: body);
        setup?.Invoke(content);
        return content.Generate(drafts);
    }

    private static string Html(string body, Action<TestContent>? setup = null)
    {
        var result = Render(body, setup);
        result.AssertNoErrors();
        return result.Document("post").Html;
    }

    [Fact]
    public void Supports_the_documented_syntax()
    {
        var html = Html("""
            ## Heading

            - item one
            - item two

            1. first
            2. second

            > A quote

            [A link](https://example.com)

            | A | B |
            |---|--:|
            | 1 | 2 |

            ```csharp
            var x = 1;
            ```

            ~~old~~ and `inline code`

            - [x] done
            """);

        Assert.Contains("<h2 id=\"heading\">Heading</h2>", html);
        Assert.Contains("<ul>", html);
        Assert.Contains("<ol>", html);
        Assert.Contains("<blockquote>", html);
        Assert.Contains("<a href=\"https://example.com\">A link</a>", html);
        Assert.Contains("<table>", html);
        Assert.Contains("<pre class=\"language-csharp\" tabindex=\"0\"><code>var x = 1;", html);
        Assert.Contains("<del>old</del>", html);
        Assert.Contains("<code>inline code</code>", html);
        Assert.Contains("type=\"checkbox\"", html);
    }

    [Fact]
    public void A_level_one_heading_in_the_body_becomes_h2()
    {
        // The post title is the page's only <h1>.
        Assert.Contains("<h2 id=\"top\">Top</h2>", Html("# Top"));
    }

    [Fact]
    public void Raw_html_is_shown_as_text_never_executed()
    {
        var html = Html("""
            <script>alert(1)</script>

            Inline <img src=x onerror=alert(1)> and <b>bold</b>.

            <!-- comment -->
            """);

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("<!--", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Theory]
    [InlineData("[x](javascript:alert(1))", "javascript")]
    [InlineData("[x](JaVaScRiPt:alert(1))", "JaVaScRiPt")]
    [InlineData("[x](javascript&#58;alert(1))", "javascript")]
    [InlineData("[x](vbscript:msgbox)", "vbscript")]
    [InlineData("[x](data:text/html;base64,PHNjcmlwdD4=)", "data")]
    [InlineData("[x](file:///etc/passwd)", "file")]
    [InlineData("![x](data:image/png;base64,AAAA)", "data")]
    [InlineData("![x](javascript:alert(1))", "javascript")]
    [InlineData("![x](mailto:a@b.c)", "mailto")]
    [InlineData("<javascript:alert(1)>", "javascript")]
    [InlineData("[x][ref]\n\n[ref]: javascript:alert(1)", "javascript")]
    public void Unsafe_url_schemes_fail_the_build(string markdown, string scheme)
    {
        var error = Render(markdown).Single(Codes.UnsafeUrl);
        Assert.Contains($"'{scheme}:'", error.Message);
        Assert.True(error.Line >= 9, error.ToString()); // reported in the body, not the front matter
    }

    [Fact]
    public void Protocol_relative_urls_fail()
    {
        Render("[x](//evil.example/x)").Single(Codes.UnsafeUrl);
    }

    [Fact]
    public void Safe_schemes_pass()
    {
        var html = Html("[a](https://a.example) [b](http://b.example) [c](mailto:me@example.com) <https://c.example> https://bare.example");
        Assert.Contains("href=\"mailto:me@example.com\"", html);
        Assert.Contains("href=\"https://bare.example\"", html);
    }

    [Fact]
    public void Relative_images_are_published_from_the_post_folder()
    {
        var html = Html("![A diagram](diagram.png) ![Nested](img/My%20Photo.jpg)", c =>
        {
            c.Asset("2026-12-17-post", "diagram.png");
            c.Asset("2026-12-17-post", "img/My Photo.jpg");
        });

        Assert.Contains("<img src=\"blog-data/assets/post/diagram.png\" loading=\"lazy\" alt=\"A diagram\" />", html);
        Assert.Contains("src=\"blog-data/assets/post/img/My%20Photo.jpg\"", html);
    }

    [Fact]
    public void Missing_image_fails_with_a_hint()
    {
        var error = Render("Text\n\n![A diagram](missing.png)").Single(Codes.BrokenLink);
        Assert.Contains("missing.png", error.Message);
        // Lines 1-8: front matter; 9: blank; 10: "Text"; 11: blank; 12: the image.
        Assert.Equal(12, error.Line);
    }

    [Fact]
    public void Images_cannot_escape_the_post_folder()
    {
        Render("![Secrets](../../../../etc/passwd)").Single(Codes.BrokenLink);
    }

    [Fact]
    public void Images_need_alt_text()
    {
        var error = Render("![](diagram.png)", c => c.Asset("2026-12-17-post", "diagram.png")).Single(Codes.AltText);
        Assert.Contains("alt text", error.Message);
    }

    [Fact]
    public void Site_links_are_made_relative_to_the_base_path()
    {
        // The site runs under /SotoLabs/ on GitHub Pages; <base href> resolves these.
        var html = Html("[Calc](/calculator) [Home](/) [Blog](/blog) [Other](/blog/other#part)", c => c.ValidPost("other", date: "2026-12-01"));
        Assert.Contains("href=\"calculator\"", html);
        Assert.Contains("href=\"./\"", html);
        Assert.Contains("href=\"blog\"", html);
        Assert.Contains("href=\"blog/other#part\"", html);
    }

    [Fact]
    public void Relative_link_to_another_posts_markdown_becomes_its_url()
    {
        var html = Html("[Last week](../2026-12-10-last-week/index.md)", c => c.ValidPost("last-week", date: "2026-12-10"));
        Assert.Contains("href=\"blog/last-week\"", html);
    }

    [Fact]
    public void Links_to_unknown_posts_fail()
    {
        Render("[Nope](/blog/does-not-exist)").Single(Codes.BrokenLink);
        Render("[Nope](not-a-file.md)").Single(Codes.BrokenLink);
    }

    [Fact]
    public void Link_from_a_published_post_to_a_draft_fails_except_in_preview()
    {
        Action<TestContent> withDraft = c => c.ValidPost("next-week", date: "2026-12-24", draft: true);
        Assert.Contains("draft", Render("[Soon](/blog/next-week)", withDraft).Single(Codes.BrokenLink).Message);
        Render("[Soon](/blog/next-week)", withDraft, drafts: true).AssertNoErrors();
    }

    [Fact]
    public void Fragment_links_point_at_the_post_itself()
    {
        var html = Html("## Part two\n\n[Jump](#part-two)");
        Assert.Contains("href=\"blog/post#part-two\"", html);
    }

    [Fact]
    public void Reading_time_is_at_least_one_minute()
    {
        Assert.Equal(1, BlogMarkdown.ReadingMinutes("Short."));
        Assert.Equal(3, BlogMarkdown.ReadingMinutes(string.Join(' ', Enumerable.Repeat("word", 450))));
    }
}
