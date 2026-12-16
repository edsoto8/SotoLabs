using System.Text;

namespace SotoLabs.Projects.Services;

public static class FileNames
{
    /// <summary>A safe download file name such as "my-board-2026-03-10.json".</summary>
    public static string For(string name, string extension)
    {
        var builder = new StringBuilder();
        foreach (var c in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
        }
        var slug = builder.ToString().Trim('-');
        if (slug.Length == 0) slug = "projects";
        if (slug.Length > 60) slug = slug[..60];
        return $"{slug}-{DateTime.Now:yyyy-MM-dd}.{extension}";
    }

    /// <summary>File name for a full backup, e.g. "sotolabs-projects-backup-2026-03-10-0930.json".</summary>
    public static string Backup(DateTimeOffset now, string? suffix = null) =>
        $"sotolabs-projects-backup{(suffix is null ? "" : "-" + suffix)}-{now.ToLocalTime():yyyy-MM-dd-HHmm}.json";
}
