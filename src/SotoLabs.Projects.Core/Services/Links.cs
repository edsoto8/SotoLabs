using System.Text.RegularExpressions;

namespace SotoLabs.Projects.Core.Services;

public enum LinkKind
{
    Web,
    GitHubRepository,
    GitHubIssue,
    GitHubPullRequest,
}

/// <summary>Validation and recognition of external links. Links are references only: nothing is fetched.</summary>
public static partial class Links
{
    /// <summary>Accepts only absolute http/https URLs (so javascript:, data: and the like are rejected).</summary>
    public static bool TryNormalize(string? input, out string url)
    {
        url = "";
        if (string.IsNullOrWhiteSpace(input)) return false;
        var text = input.Trim();
        // Add https:// only to text that has no scheme at all ("example.com/x", "example.com:8080"). Text that
        // starts with a scheme such as "javascript:" is left alone, so it is rejected below instead of being
        // turned into the user-info part of an https URL.
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        var hasScheme = colon > 0 && (slash < 0 || colon < slash) && !text[..colon].Contains('.', StringComparison.Ordinal);
        if (!hasScheme && !text.Contains("://", StringComparison.Ordinal) && text.Contains('.', StringComparison.Ordinal) && !text.Contains(' ', StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (string.IsNullOrEmpty(uri.Host)) return false;
        url = uri.AbsoluteUri;
        return true;
    }

    public static bool IsSafe(string? url) => TryNormalize(url, out var normalized) && normalized.Length > 0;

    /// <summary>The normalized http(s) URL to put in an href, or null when the text is not a safe link.</summary>
    public static string? SafeHref(string? url) => TryNormalize(url, out var normalized) ? normalized : null;

    public static LinkKind Classify(string url)
    {
        var match = GitHubPattern().Match(url);
        if (!match.Success) return LinkKind.Web;
        return match.Groups["kind"].Value switch
        {
            "issues" => LinkKind.GitHubIssue,
            "pull" => LinkKind.GitHubPullRequest,
            "" => LinkKind.GitHubRepository,
            _ => LinkKind.GitHubRepository,
        };
    }

    /// <summary>A readable name: "owner/repo#12" for GitHub issues/PRs, "owner/repo" for repositories, else the host and path.</summary>
    public static string Describe(string url)
    {
        var match = GitHubPattern().Match(url);
        if (match.Success)
        {
            var repo = $"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}";
            return match.Groups["number"].Success ? $"{repo}#{match.Groups["number"].Value}" : repo;
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            var path = uri.AbsolutePath.TrimEnd('/');
            return path.Length is > 0 and < 40 ? uri.Host + path : uri.Host;
        }
        return url;
    }

    [GeneratedRegex(@"^https?://(www\.)?github\.com/(?<owner>[\w.-]+)/(?<repo>[\w.-]+?)(\.git)?(/(?<kind>issues|pull)/(?<number>\d+))?([/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubPattern();
}
