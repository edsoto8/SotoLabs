using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Tests;

public class LinkTests
{
    [Theory]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("http://example.com/path?q=1#frag", "http://example.com/path?q=1#frag")]
    [InlineData("  https://example.com/a  ", "https://example.com/a")]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("www.example.com/docs", "https://www.example.com/docs")]
    [InlineData("github.com/acme/rocket", "https://github.com/acme/rocket")]
    [InlineData("HTTPS://EXAMPLE.COM/A", "https://example.com/A")]
    public void TryNormalize_AcceptsHttpAndHttps(string input, string expected)
    {
        Assert.True(Links.TryNormalize(input, out var url));
        Assert.Equal(expected, url);
        Assert.True(Links.IsSafe(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JAVASCRIPT:alert(1)")]
    [InlineData("javascript:alert(document.cookie)")]
    [InlineData("javascript://example.com/%0Aalert(1)")]
    [InlineData(" javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("file:///etc/passwd")]
    [InlineData("file://server/share/x.txt")]
    [InlineData("ftp://example.com/file")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("not a url")]
    [InlineData("https://")]
    [InlineData("/relative/path")]
    public void TryNormalize_RejectsEverythingElse(string? input)
    {
        Assert.False(Links.TryNormalize(input, out var url));
        Assert.Equal("", url);
        Assert.False(Links.IsSafe(input));
    }

    [Theory]
    [InlineData("https://github.com/acme/rocket", LinkKind.GitHubRepository, "acme/rocket")]
    [InlineData("https://github.com/acme/rocket/", LinkKind.GitHubRepository, "acme/rocket")]
    [InlineData("https://www.github.com/acme/rocket.git", LinkKind.GitHubRepository, "acme/rocket")]
    [InlineData("https://github.com/acme/rocket/tree/main/src", LinkKind.GitHubRepository, "acme/rocket")]
    [InlineData("https://github.com/acme/rocket/issues/12", LinkKind.GitHubIssue, "acme/rocket#12")]
    [InlineData("https://github.com/acme/rocket/issues/12#issuecomment-1", LinkKind.GitHubIssue, "acme/rocket#12")]
    [InlineData("https://github.com/acme/my.repo-name/pull/345", LinkKind.GitHubPullRequest, "acme/my.repo-name#345")]
    [InlineData("https://github.com/acme/rocket/pull/345/files", LinkKind.GitHubPullRequest, "acme/rocket#345")]
    [InlineData("http://GitHub.com/acme/rocket/pull/1", LinkKind.GitHubPullRequest, "acme/rocket#1")]
    [InlineData("https://example.com/docs/page", LinkKind.Web, "example.com/docs/page")]
    [InlineData("https://example.com/", LinkKind.Web, "example.com")]
    [InlineData("https://github.com/acme", LinkKind.Web, "github.com/acme")]
    [InlineData("https://notgithub.com/acme/rocket", LinkKind.Web, "notgithub.com/acme/rocket")]
    public void ClassifyAndDescribe(string url, LinkKind kind, string description)
    {
        Assert.Equal(kind, Links.Classify(url));
        Assert.Equal(description, Links.Describe(url));
    }

    [Fact]
    public void Describe_LongPath_ShowsOnlyHost()
    {
        Assert.Equal("example.com", Links.Describe("https://example.com/" + new string('a', 60)));
    }
}
