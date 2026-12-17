using System.Globalization;
using System.Text;
using SotoLabs.Blog.Models;

namespace SotoLabs.BlogBuilder;

internal static class Slugs
{
    /// <summary>"What I learned building a CSV Explorer in Blazor" → "what-i-learned-building-a-csv-explorer-in-blazor".</summary>
    public static string FromTitle(string title)
    {
        var builder = new StringBuilder();
        foreach (var c in title.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue; // é → e
            var lower = char.ToLowerInvariant(c);
            if (lower is >= 'a' and <= 'z' or >= '0' and <= '9') builder.Append(lower);
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
        }
        var slug = builder.ToString().Trim('-');
        if (slug.Length > BlogPaths.MaxSlugLength)
        {
            slug = slug[..BlogPaths.MaxSlugLength];
            var lastHyphen = slug.LastIndexOf('-');
            if (lastHyphen > BlogPaths.MaxSlugLength / 2) slug = slug[..lastHyphen];
            slug = slug.Trim('-');
        }
        return slug;
    }
}
