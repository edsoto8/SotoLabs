namespace SotoLabs.Projects.Services;

/// <summary>Which files may be stored as attachments.</summary>
public static class AttachmentRules
{
    /// <summary>File extensions that can be attached (and restored from a backup). Files are never executed.</summary>
    public static readonly string[] AllowedExtensions =
    [
        "png", "jpg", "jpeg", "gif", "webp", "bmp", "svg",
        "txt", "md", "csv", "tsv", "json", "log", "xml", "yml", "yaml",
        "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp", "rtf",
        "zip", "7z", "gz", "tar",
    ];

    /// <summary>The largest file a backup may restore: the highest limit the settings allow.</summary>
    public const long MaxRestoreBytes = 50L * 1024 * 1024;
}
