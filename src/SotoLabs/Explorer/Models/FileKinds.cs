namespace SotoLabs.Explorer.Models;

public enum FileKind
{
    Folder,
    Code,
    Text,
    Markup,
    Data,
    Config,
    Image,
    Pdf,
    Audio,
    Video,
    Archive,
    Document,
    Spreadsheet,
    Presentation,
    Font,
    Executable,
    Other,
}

/// <summary>How a file can be previewed safely.</summary>
public enum PreviewKind
{
    None,
    Text,
    Csv,
    Image,
    Pdf,
    Audio,
    Video,
}

/// <summary>Extension-based classification. Nothing here opens or executes a file.</summary>
public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> ByExtension = Build();

    /// <summary>Extensions treated as readable text (preview, content search).</summary>
    public static readonly IReadOnlySet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "text", "md", "markdown", "mdx", "rst", "adoc", "log", "csv", "tsv",
        "cs", "csx", "vb", "fs", "fsx", "razor", "cshtml", "vbhtml", "xaml", "csproj", "vbproj", "fsproj", "sln", "slnx", "props", "targets", "nuspec", "resx",
        "js", "mjs", "cjs", "jsx", "ts", "tsx", "mts", "cts", "vue", "svelte", "astro",
        "json", "jsonc", "json5", "xml", "xsd", "xsl", "xslt", "html", "htm", "xhtml", "css", "scss", "sass", "less", "svg",
        "yaml", "yml", "toml", "ini", "cfg", "conf", "config", "env", "properties", "editorconfig", "gitignore", "gitattributes", "dockerignore", "npmrc", "nvmrc",
        "ps1", "psm1", "psd1", "sh", "bash", "zsh", "fish", "bat", "cmd",
        "sql", "py", "pyi", "rb", "go", "rs", "java", "kt", "kts", "scala", "groovy", "gradle", "c", "h", "cpp", "cc", "cxx", "hpp", "hh", "m", "mm", "swift",
        "php", "pl", "pm", "lua", "r", "dart", "ex", "exs", "erl", "hs", "clj", "elm", "graphql", "gql", "proto", "tf", "hcl", "bicep",
        "dockerfile", "makefile", "cmake", "mk", "lock", "diff", "patch", "srt", "vtt", "tex", "bib", "http", "rest",
    };

    /// <summary>Extension-less file names that are text.</summary>
    public static readonly IReadOnlySet<string> TextFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Dockerfile", "Makefile", "LICENSE", "README", "CHANGELOG", "AUTHORS", "CONTRIBUTING", "NOTICE", "Procfile", "Gemfile", "Rakefile", "Jenkinsfile", "Vagrantfile", "CODEOWNERS",
        ".gitignore", ".gitattributes", ".editorconfig", ".dockerignore", ".npmrc", ".nvmrc", ".prettierrc", ".eslintrc", ".env", ".babelrc", ".gitmodules",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { "png", "jpg", "jpeg", "gif", "webp", "bmp", "ico", "avif", "svg" };
    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase) { "mp3", "wav", "ogg", "oga", "m4a", "aac", "flac", "opus", "weba" };
    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase) { "mp4", "webm", "ogv", "mov", "m4v" };

    private static Dictionary<string, FileKind> Build()
    {
        var map = new Dictionary<string, FileKind>(StringComparer.OrdinalIgnoreCase);
        void Add(FileKind kind, params string[] exts)
        {
            foreach (var e in exts) map[e] = kind;
        }

        Add(FileKind.Code, "cs", "csx", "vb", "fs", "fsx", "razor", "cshtml", "js", "mjs", "cjs", "jsx", "ts", "tsx", "mts", "cts", "vue", "svelte", "astro",
            "py", "pyi", "rb", "go", "rs", "java", "kt", "kts", "scala", "groovy", "c", "h", "cpp", "cc", "cxx", "hpp", "hh", "m", "mm", "swift", "php", "pl", "pm",
            "lua", "r", "dart", "ex", "exs", "erl", "hs", "clj", "elm", "sql", "ps1", "psm1", "psd1", "sh", "bash", "zsh", "fish", "bat", "cmd", "graphql", "gql",
            "proto", "tf", "hcl", "bicep", "css", "scss", "sass", "less", "gradle", "cmake", "mk", "dockerfile", "makefile");
        Add(FileKind.Markup, "html", "htm", "xhtml", "xml", "xsd", "xsl", "xslt", "xaml", "md", "markdown", "mdx", "rst", "adoc", "tex", "svg");
        Add(FileKind.Text, "txt", "text", "log", "srt", "vtt", "diff", "patch", "bib", "rtf");
        Add(FileKind.Data, "json", "jsonc", "json5", "csv", "tsv", "parquet", "sqlite", "db", "mdb", "accdb", "ndjson", "jsonl", "geojson");
        Add(FileKind.Config, "yaml", "yml", "toml", "ini", "cfg", "conf", "config", "env", "properties", "editorconfig", "gitignore", "gitattributes", "dockerignore",
            "npmrc", "nvmrc", "csproj", "vbproj", "fsproj", "sln", "slnx", "props", "targets", "nuspec", "resx", "lock", "http", "rest");
        Add(FileKind.Image, "png", "jpg", "jpeg", "gif", "webp", "bmp", "ico", "avif", "tif", "tiff", "heic", "heif", "psd", "raw", "cr2", "nef");
        Add(FileKind.Pdf, "pdf");
        Add(FileKind.Audio, "mp3", "wav", "ogg", "oga", "m4a", "aac", "flac", "opus", "weba", "wma", "mid", "midi");
        Add(FileKind.Video, "mp4", "webm", "ogv", "mov", "m4v", "avi", "mkv", "wmv", "flv");
        Add(FileKind.Archive, "zip", "7z", "rar", "tar", "gz", "tgz", "bz2", "xz", "zst", "nupkg", "jar", "war", "iso", "dmg", "cab");
        Add(FileKind.Document, "doc", "docx", "odt", "pages", "epub");
        Add(FileKind.Spreadsheet, "xls", "xlsx", "xlsm", "ods", "numbers");
        Add(FileKind.Presentation, "ppt", "pptx", "odp", "key");
        Add(FileKind.Font, "ttf", "otf", "woff", "woff2", "eot");
        Add(FileKind.Executable, "exe", "dll", "msi", "app", "apk", "so", "dylib", "bin", "com", "pdb", "wasm", "class", "o", "obj", "lib", "a");
        return map;
    }

    public static FileKind FromExtension(string extension, string? name = null)
    {
        if (extension.Length > 0 && ByExtension.TryGetValue(extension, out var kind)) return kind;
        if (name is not null && TextFileNames.Contains(name))
        {
            return name.StartsWith('.') ? FileKind.Config : name is "Dockerfile" or "Makefile" or "Jenkinsfile" or "Vagrantfile" ? FileKind.Code : FileKind.Text;
        }

        return FileKind.Other;
    }

    public static bool IsText(string extension, string name) =>
        (extension.Length > 0 && TextExtensions.Contains(extension)) || TextFileNames.Contains(name);

    /// <summary>
    /// Preview kind. HTML and SVG source are shown as text (never rendered as active content);
    /// SVG images are additionally safe to show through &lt;img&gt;, where scripts never run.
    /// </summary>
    public static PreviewKind PreviewFor(FileEntry entry) => PreviewFor(entry.Extension, entry.Name, entry.IsDirectory);

    public static PreviewKind PreviewFor(string extension, string name, bool isDirectory = false)
    {
        if (isDirectory) return PreviewKind.None;
        if (extension is "csv" or "tsv") return PreviewKind.Csv;
        if (ImageExtensions.Contains(extension)) return PreviewKind.Image;
        if (extension == "pdf") return PreviewKind.Pdf;
        if (AudioExtensions.Contains(extension)) return PreviewKind.Audio;
        if (VideoExtensions.Contains(extension)) return PreviewKind.Video;
        return IsText(extension, name) ? PreviewKind.Text : PreviewKind.None;
    }

    /// <summary>Human-readable type column text, e.g. "C# source", "PNG image".</summary>
    public static string Describe(FileEntry entry)
    {
        if (entry.IsDirectory) return "Folder";
        var ext = entry.Extension;
        return ext switch
        {
            "cs" => "C# source",
            "razor" => "Razor component",
            "csproj" => ".NET project",
            "sln" or "slnx" => "Visual Studio solution",
            "js" or "mjs" or "cjs" => "JavaScript",
            "ts" or "mts" or "cts" => "TypeScript",
            "tsx" => "TypeScript JSX",
            "jsx" => "JavaScript JSX",
            "json" => "JSON",
            "md" or "markdown" => "Markdown",
            "sql" => "SQL script",
            "ps1" => "PowerShell script",
            "py" => "Python",
            "html" or "htm" => "HTML document",
            "css" => "CSS stylesheet",
            "xml" => "XML document",
            "yaml" or "yml" => "YAML",
            "txt" => "Text document",
            "log" => "Log file",
            "csv" => "CSV data",
            "pdf" => "PDF document",
            "zip" => "ZIP archive",
            "" => entry.Kind == FileKind.Other ? "File" : KindName(entry.Kind),
            _ => entry.Kind switch
            {
                FileKind.Image or FileKind.Audio or FileKind.Video or FileKind.Archive or FileKind.Font =>
                    $"{ext.ToUpperInvariant()} {KindName(entry.Kind).ToLowerInvariant()}",
                FileKind.Other => $"{ext.ToUpperInvariant()} file",
                _ => $"{KindName(entry.Kind)} ({ext.ToUpperInvariant()})",
            },
        };
    }

    public static string KindName(FileKind kind) => kind switch
    {
        FileKind.Folder => "Folder",
        FileKind.Code => "Source code",
        FileKind.Text => "Text",
        FileKind.Markup => "Markup",
        FileKind.Data => "Data",
        FileKind.Config => "Configuration",
        FileKind.Image => "Image",
        FileKind.Pdf => "PDF",
        FileKind.Audio => "Audio",
        FileKind.Video => "Video",
        FileKind.Archive => "Archive",
        FileKind.Document => "Document",
        FileKind.Spreadsheet => "Spreadsheet",
        FileKind.Presentation => "Presentation",
        FileKind.Font => "Font",
        FileKind.Executable => "Binary",
        _ => "File",
    };

    /// <summary>Parses the type: search operator ("folder", "image", "code", ...).</summary>
    public static bool TryParseKind(string text, out FileKind kind)
    {
        kind = text.ToLowerInvariant() switch
        {
            "folder" or "dir" or "directory" => FileKind.Folder,
            "code" or "source" or "src" => FileKind.Code,
            "text" or "txt" => FileKind.Text,
            "markup" or "doc-markup" => FileKind.Markup,
            "data" => FileKind.Data,
            "config" or "configuration" => FileKind.Config,
            "image" or "img" or "picture" or "photo" => FileKind.Image,
            "pdf" => FileKind.Pdf,
            "audio" or "music" or "sound" => FileKind.Audio,
            "video" or "movie" => FileKind.Video,
            "archive" or "zip" or "compressed" => FileKind.Archive,
            "document" or "doc" => FileKind.Document,
            "spreadsheet" or "sheet" => FileKind.Spreadsheet,
            "presentation" or "slides" => FileKind.Presentation,
            "font" => FileKind.Font,
            "binary" or "executable" or "exe" => FileKind.Executable,
            "other" => FileKind.Other,
            _ => (FileKind)(-1),
        };
        return (int)kind >= 0;
    }

    /// <summary>Icon key used by the Icon component.</summary>
    public static string IconFor(FileKind kind) => kind switch
    {
        FileKind.Folder => "folder",
        FileKind.Code => "code",
        FileKind.Text or FileKind.Markup or FileKind.Document => "doc",
        FileKind.Data or FileKind.Spreadsheet => "table",
        FileKind.Config => "gear",
        FileKind.Image => "image",
        FileKind.Pdf => "pdf",
        FileKind.Audio => "audio",
        FileKind.Video => "video",
        FileKind.Archive => "archive",
        FileKind.Executable => "binary",
        _ => "file",
    };
}
