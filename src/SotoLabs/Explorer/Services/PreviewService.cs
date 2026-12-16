using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public sealed class PreviewOptions
{
    /// <summary>Text previews decode at most this many bytes (Settings → Preview size limit).</summary>
    public long MaxTextBytes { get; init; } = 2 * 1024 * 1024;

    public int CsvMaxRows { get; init; } = 500;

    public static PreviewOptions From(ExplorerSettings settings) => new() { MaxTextBytes = settings.PreviewMaxKb * 1024L };
}

/// <summary>What a preview shows. Exactly one of Text, Csv or Url is set for a successful preview.</summary>
public sealed class PreviewContent
{
    public PreviewKind Kind { get; init; }
    public bool Ok { get; init; }
    public FsErrorKind ErrorKind { get; init; }
    public string? Error { get; init; }

    public string? Text { get; init; }
    public string Encoding { get; init; } = "UTF-8";
    public bool Truncated { get; init; }

    /// <summary>A file with a text extension that turned out to contain binary data; shown as unsupported.</summary>
    public bool Binary { get; init; }

    public int LineCount { get; init; }

    public string? Url { get; init; }
    public string? MimeType { get; init; }

    public CsvTable? Csv { get; init; }

    public long Size { get; init; }
    public long ModifiedMs { get; init; }

    /// <summary>Syntax-highlighting language for preview.js, from the extension.</summary>
    public string Language { get; init; } = "";

    /// <summary>Bytes decoded for a truncated text preview.</summary>
    public long BytesShown { get; init; }

    public bool IsUnsupported => Ok && (Kind == PreviewKind.None || Binary);

    public static PreviewContent Failed(PreviewKind kind, FsErrorKind error, string? message) =>
        new() { Kind = kind, Ok = false, ErrorKind = error, Error = message };

    public string ErrorText => ErrorKind switch
    {
        FsErrorKind.NotFound => "The file no longer exists.",
        FsErrorKind.PermissionDenied => "Access was revoked — reconnect the location.",
        FsErrorKind.Unavailable => "The location is unavailable. It may have been moved or disconnected.",
        FsErrorKind.Cancelled => "Preview cancelled.",
        _ => string.IsNullOrWhiteSpace(Error) ? "The file couldn't be read." : $"The file couldn't be read: {Error}",
    };
}

/// <summary>
/// Loads preview content safely. Text-like files (including HTML, XML and SVG source) are read
/// as text and rendered by <c>preview.js</c> with <c>textContent</c> only, so markup is never
/// interpreted. Images, PDFs and media get a blob: URL whose MIME type comes from an allow-list
/// in <c>fs.js</c>; anything else is served as application/octet-stream. SVG files are shown as
/// source text: an <c>&lt;img&gt;</c> would be safe (scripts never run in images) but the source
/// is what developers usually want, and it avoids treating untrusted markup as a document at all.
/// </summary>
public sealed class PreviewService(IReadOnlyFileSystem fs)
{
    public async Task<PreviewContent> LoadAsync(FileEntry entry, PreviewOptions options, string owner, CancellationToken cancellationToken = default)
    {
        var kind = KindFor(entry);
        if (entry.IsDirectory) return new PreviewContent { Kind = PreviewKind.None, Ok = true };

        try
        {
            switch (kind)
            {
                case PreviewKind.Text:
                case PreviewKind.Csv:
                {
                    var read = await fs.ReadTextAsync(entry.RootId, entry.Path, Math.Max(1024, options.MaxTextBytes), cancellationToken);
                    if (!read.Ok) return PreviewContent.Failed(kind, read.Error, read.Message);
                    if (read.Binary)
                    {
                        return new PreviewContent { Kind = kind, Ok = true, Binary = true, Size = read.Size, ModifiedMs = read.ModifiedMs };
                    }

                    var shown = read.Truncated ? Math.Min(read.Size, Math.Max(1024, options.MaxTextBytes)) : read.Size;
                    if (kind == PreviewKind.Csv)
                    {
                        var table = CsvPreviewParser.Parse(read.Text, options.CsvMaxRows, extension: entry.Extension);
                        return new PreviewContent
                        {
                            Kind = kind, Ok = true, Csv = table, Text = read.Text, Encoding = read.Encoding, Truncated = read.Truncated,
                            Size = read.Size, ModifiedMs = read.ModifiedMs, LineCount = CountLines(read.Text), BytesShown = shown,
                            Language = "csv",
                        };
                    }

                    return new PreviewContent
                    {
                        Kind = kind, Ok = true, Text = read.Text, Encoding = read.Encoding, Truncated = read.Truncated,
                        Size = read.Size, ModifiedMs = read.ModifiedMs, LineCount = CountLines(read.Text), BytesShown = shown,
                        Language = LanguageFor(entry.Extension, entry.Name),
                    };
                }

                case PreviewKind.Image:
                case PreviewKind.Pdf:
                case PreviewKind.Audio:
                case PreviewKind.Video:
                {
                    var url = await fs.CreateObjectUrlAsync(entry.RootId, entry.Path, owner);
                    if (!url.Ok) return PreviewContent.Failed(kind, url.Error, url.Message);
                    return new PreviewContent
                    {
                        Kind = kind, Ok = true, Url = url.Url, MimeType = url.MimeType, Size = url.Size, ModifiedMs = url.ModifiedMs,
                    };
                }

                default:
                {
                    // No preview: only metadata. Refresh it so the header shows current values.
                    var stat = await fs.StatAsync(entry.RootId, entry.Path, cancellationToken);
                    if (stat is null) return PreviewContent.Failed(kind, FsErrorKind.NotFound, null);
                    return new PreviewContent { Kind = PreviewKind.None, Ok = true, Size = stat.Size ?? 0, ModifiedMs = stat.ModifiedMs ?? 0 };
                }
            }
        }
        catch (OperationCanceledException)
        {
            return PreviewContent.Failed(kind, FsErrorKind.Cancelled, null);
        }
    }

    public Task ReleaseAsync(string owner) => fs.ReleaseObjectUrlsAsync(owner);

    /// <summary>
    /// SVG is previewed as source text (see class remarks); everything else follows
    /// <see cref="FileKinds.PreviewFor(FileEntry)"/>.
    /// </summary>
    public static PreviewKind KindFor(FileEntry entry)
    {
        if (entry.IsDirectory) return PreviewKind.None;
        if (entry.Extension == "svg") return PreviewKind.Text;
        return FileKinds.PreviewFor(entry);
    }

    public static int CountLines(string text)
    {
        if (text.Length == 0) return 0;
        var lines = 1;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') lines++;
            else if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                lines++;
            }
        }

        // A trailing newline does not start a visible line.
        if (text[^1] is '\n' or '\r') lines--;
        return lines;
    }

    /// <summary>Highlighter language key understood by preview.js ("" = plain text).</summary>
    public static string LanguageFor(string extension, string name)
    {
        if (name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase)) return "shell";
        if (name.Equals("Makefile", StringComparison.OrdinalIgnoreCase)) return "shell";
        return extension switch
        {
            "cs" or "csx" or "java" or "kt" or "kts" or "scala" or "groovy" or "gradle" or "c" or "h" or "cpp" or "cc" or "cxx" or "hpp" or "hh"
                or "go" or "rs" or "swift" or "dart" or "php" or "m" or "mm" or "fs" or "fsx" or "vb" => "csharp",
            "razor" or "cshtml" => "html",
            "js" or "mjs" or "cjs" or "jsx" or "ts" or "tsx" or "mts" or "cts" or "vue" or "svelte" or "astro" => "js",
            "json" or "jsonc" or "json5" or "ndjson" or "jsonl" or "geojson" => "json",
            "sql" => "sql",
            "xml" or "xsd" or "xsl" or "xslt" or "xaml" or "csproj" or "vbproj" or "fsproj" or "props" or "targets" or "nuspec" or "resx"
                or "svg" or "slnx" or "config" => "xml",
            "html" or "htm" or "xhtml" => "html",
            "css" or "scss" or "sass" or "less" => "css",
            "yaml" or "yml" => "yaml",
            "toml" or "ini" or "cfg" or "conf" or "properties" or "editorconfig" or "env" => "ini",
            "md" or "markdown" or "mdx" => "markdown",
            "ps1" or "psm1" or "psd1" => "powershell",
            "py" or "pyi" => "python",
            "sh" or "bash" or "zsh" or "fish" or "bat" or "cmd" or "dockerfile" or "makefile" or "mk" => "shell",
            "rb" => "python",
            _ => "",
        };
    }
}

/// <summary>Formatting used by preview components.</summary>
public static class PreviewFormat
{
    private static readonly string[] Units = ["bytes", "KB", "MB", "GB", "TB"];

    /// <summary>Binary units, e.g. "1.5 MB" (1 KB = 1024 bytes).</summary>
    public static string Size(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : $"{bytes:N0} bytes";
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value >= 100 ? $"{value:N0} {Units[unit]}" : $"{value:0.#} {Units[unit]}";
    }

    /// <summary>Local date and time, e.g. "2026-03-14 09:26".</summary>
    public static string Date(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
