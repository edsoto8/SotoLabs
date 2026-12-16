using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Tests;

public class MarkdownTests
{
    private const string LinkAttrs = "target=\"_blank\" rel=\"noopener noreferrer nofollow\"";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n  ")]
    public void Empty_ProducesEmptyString(string? input) => Assert.Equal("", Markdown.ToHtml(input));

    [Fact]
    public void Headings_MapToH3ToH5()
    {
        Assert.Equal("<h3>One</h3><h4>Two</h4><h5>Three</h5>", Markdown.ToHtml("# One\n## Two\n### Three"));
        Assert.Equal("<p>#### Four</p>", Markdown.ToHtml("#### Four"));
        Assert.Equal("<p>#NoSpace</p>", Markdown.ToHtml("#NoSpace"));
    }

    [Fact]
    public void Paragraphs_AndLineBreaks()
    {
        Assert.Equal("<p>a<br>b</p><p>c</p>", Markdown.ToHtml("a\nb\n\nc"));
        Assert.Equal("<p>a<br>b</p>", Markdown.ToHtml("a\r\nb"));
    }

    [Fact]
    public void Lists_BulletOrderedAndTasks()
    {
        Assert.Equal("<ul><li>one</li><li>two</li><li>three</li></ul>", Markdown.ToHtml("- one\n* two\n+ three"));
        Assert.Equal("<ol><li>first</li><li>second</li></ol>", Markdown.ToHtml("1. first\n2) second"));
        Assert.Equal("<ul><li>a</li></ul><ol><li>b</li></ol>", Markdown.ToHtml("- a\n1. b"));
        Assert.Equal("<ul><li class=\"md-task\">☑ done</li><li class=\"md-task\">☐ todo</li></ul>", Markdown.ToHtml("- [x] done\n- [ ] todo"));
        Assert.Equal("<ul><li>a</li></ul><p>after</p>", Markdown.ToHtml("- a\nafter"));
    }

    [Fact]
    public void Quotes_AndRules()
    {
        Assert.Equal("<blockquote>quoted <strong>text</strong></blockquote>", Markdown.ToHtml("> quoted **text**"));
        Assert.Equal("<p>a</p><hr><p>b</p>", Markdown.ToHtml("a\n---\nb"));
    }

    [Fact]
    public void Code_BlocksAndSpans_AreNotFormatted()
    {
        Assert.Equal("<pre><code>var x = **1**;\n  y</code></pre>", Markdown.ToHtml("```\nvar x = **1**;\n  y\n```"));
        Assert.Equal("<p>use <code>**raw**</code> here</p>", Markdown.ToHtml("use `**raw**` here"));
        Assert.Equal("<pre><code>unterminated</code></pre>", Markdown.ToHtml("```\nunterminated"));
    }

    [Fact]
    public void Inline_BoldItalicStrike()
    {
        Assert.Equal("<p><strong>bold</strong> <em>it</em> <em>also</em> <del>gone</del></p>", Markdown.ToHtml("**bold** *it* _also_ ~~gone~~"));
        Assert.Equal("<p>snake_case_name stays</p>", Markdown.ToHtml("snake_case_name stays"));
        Assert.Equal("<p>2 * 3 * 4</p>", Markdown.ToHtml("2 * 3 * 4"));
    }

    [Fact]
    public void Links_MarkdownAndBare()
    {
        Assert.Equal($"<p><a href=\"https://example.com/docs\" {LinkAttrs}>Docs</a></p>", Markdown.ToHtml("[Docs](https://example.com/docs)"));
        Assert.Equal($"<p>see <a href=\"https://example.com/a?b=1&amp;c=2\" {LinkAttrs}>https://example.com/a?b=1&amp;c=2</a>.</p>",
            Markdown.ToHtml("see https://example.com/a?b=1&c=2."));
        // Relative or scheme-less markdown links are left as text.
        Assert.Equal("<p>[x](/relative)</p>", Markdown.ToHtml("[x](/relative)"));
    }

    [Fact]
    public void BareUrl_WithUnderscoresOrStars_KeepsHrefIntact()
    {
        var html = Markdown.ToHtml("Spec: https://example.com/docs/_draft_/v2");
        Assert.Contains("href=\"https://example.com/docs/_draft_/v2\"", html);
        Assert.DoesNotContain("<em>", html);
    }

    [Fact]
    public void BareUrl_WithDoubleStars_KeepsHrefIntact()
    {
        var html = Markdown.ToHtml("https://example.com/**x**/y");
        Assert.Contains("href=\"https://example.com/**x**/y\"", html);
        Assert.DoesNotContain("<strong>", html);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<SCRIPT SRC=//evil.example/x.js></SCRIPT>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("<img src=\"x\" onerror=\"alert('x')\">")]
    [InlineData("[x](javascript:alert(1))")]
    [InlineData("[x](JavaScript:alert(document.cookie))")]
    [InlineData("[x](  javascript:alert(1)  )")]
    [InlineData("[x](javascript://example.com/%0aalert(1))")]
    [InlineData("[x](data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg==)")]
    [InlineData("[x](vbscript:msgbox(1))")]
    [InlineData("javascript:alert(1)")]
    [InlineData("[x](https://example.com/\"onmouseover=\"alert(1))")]
    [InlineData("[x\" onmouseover=\"alert(1)](https://example.com)")]
    [InlineData("https://example.com/\"onmouseover=\"alert(1)")]
    [InlineData("https://example.com/'onmouseover='alert(1)")]
    [InlineData("https://example.com/<script>alert(1)</script>")]
    [InlineData("```\n<script>alert(1)</script>\n<img src=x onerror=alert(1)>\n```")]
    [InlineData("`<script>alert(1)</script>`")]
    [InlineData("# <script>alert(1)</script>")]
    [InlineData("- <img src=x onerror=alert(1)>")]
    [InlineData("> <iframe src=javascript:alert(1)>")]
    [InlineData("**<svg onload=alert(1)>**")]
    [InlineData("[<img src=x onerror=alert(1)>](https://example.com)")]
    [InlineData("<a href=\"javascript:alert(1)\">click</a>")]
    [InlineData("\u0003" + "0\u0004 [a](https://example.com)")]
    [InlineData("\u0001" + "0\u0002 `<b>`")]
    public void Xss_IsNeutralized(string input)
    {
        var html = Markdown.ToHtml(input);
        Qa.AssertSafeHtml(html);
    }

    [Fact]
    public void RawHtml_IsShownAsText()
    {
        Assert.Equal("<p>&lt;b&gt;hi&lt;/b&gt; &amp; &quot;q&quot;</p>", Markdown.ToHtml("<b>hi</b> & \"q\""));
        Assert.Equal("<pre><code>&lt;script&gt;x&lt;/script&gt;</code></pre>", Markdown.ToHtml("```\n<script>x</script>\n```"));
    }

    [Fact]
    public void JavascriptLink_IsLeftAsPlainText()
    {
        var html = Markdown.ToHtml("[x](javascript:alert(1))");
        Assert.DoesNotContain("<a", html);
        Assert.StartsWith("<p>[x]", html);
    }

    [Fact]
    public void LinkUrl_WithQuote_IsEscapedInsideHref()
    {
        var html = Markdown.ToHtml("[x](https://example.com/a\"b)");
        Qa.AssertSafeHtml(html);
        var href = System.Text.RegularExpressions.Regex.Match(html, "href=\"([^\"]*)\"");
        Assert.True(href.Success);
        Assert.DoesNotContain("\"", href.Groups[1].Value);
    }
}
