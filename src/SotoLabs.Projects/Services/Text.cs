using System.Globalization;

namespace SotoLabs.Projects.Services;

public static class Text
{
    /// <summary>"1 card", "3 cards"; pass <paramref name="plural"/> for irregular words.</summary>
    public static string Count(int n, string singular, string? plural = null) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? singular : plural ?? singular + "s");
}
