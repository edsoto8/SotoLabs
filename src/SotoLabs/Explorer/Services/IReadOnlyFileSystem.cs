using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// Read-only access to mounted locations. There are deliberately no create, write, rename,
/// move or delete members: Version 1 never modifies the user's files. A future writable
/// version would add a separate <c>IWritableFileSystem</c> rather than widen this interface,
/// so every existing caller keeps its read-only guarantee.
/// </summary>
public interface IReadOnlyFileSystem
{
    /// <summary>Lists a directory: names and kinds only (fast). Sizes and dates come from <see cref="LoadMetadataAsync"/>.</summary>
    Task<DirectoryListing> ListAsync(string rootId, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fills <see cref="FileEntry.Size"/> and <see cref="FileEntry.ModifiedMs"/> for files of a listing,
    /// <paramref name="count"/> entries starting at <paramref name="start"/>. Returns false if the listing expired.
    /// </summary>
    Task<bool> LoadMetadataAsync(DirectoryListing listing, int start, int count, CancellationToken cancellationToken = default);

    /// <summary>Metadata for one entry, or null when it no longer exists.</summary>
    Task<FileEntry?> StatAsync(string rootId, string path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Recursively enumerates a subtree in batches (breadth-first, bounded concurrency). Directories
    /// whose name is in <see cref="WalkOptions.Exclusions"/> are reported but not descended into.
    /// </summary>
    IAsyncEnumerable<WalkBatch> WalkAsync(string rootId, string path, WalkOptions options, CancellationToken cancellationToken = default);

    /// <summary>Reads a file as text (UTF-8 / UTF-16 with BOM). Binary files are detected and not decoded.</summary>
    Task<TextReadResult> ReadTextAsync(string rootId, string path, long maxBytes, CancellationToken cancellationToken = default);

    /// <summary>Reads several files at once (content search). Results are in the order of <paramref name="paths"/>.</summary>
    Task<IReadOnlyList<TextReadResult>> ReadTextBatchAsync(string rootId, IReadOnlyList<string> paths, long maxBytes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a blob: URL for previewing an image, PDF or media file. URLs are grouped by
    /// <paramref name="owner"/> and released together with <see cref="ReleaseObjectUrlsAsync"/>.
    /// </summary>
    Task<ObjectUrlResult> CreateObjectUrlAsync(string rootId, string path, string owner);

    Task ReleaseObjectUrlsAsync(string owner);

    /// <summary>Saves a copy of the file through the browser's download mechanism. The source is never modified.</summary>
    Task<bool> DownloadAsync(string rootId, string path);
}

public enum FsErrorKind
{
    None,
    NotFound,
    PermissionDenied,
    NotADirectory,
    Unavailable,
    Cancelled,
    Other,
}

public sealed class DirectoryListing
{
    public string RootId { get; init; } = "";
    public string Path { get; init; } = "";
    public bool Ok { get; init; }
    public FsErrorKind Error { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<FileEntry> Entries { get; init; } = [];

    /// <summary>Opaque id the browser module uses to find the handles of this listing again.</summary>
    public string? Token { get; init; }

    /// <summary>When the listing was read (ms since epoch).</summary>
    public long ReadAt { get; init; }

    /// <summary>True once sizes and dates of every file are loaded.</summary>
    public bool MetadataComplete { get; set; }

    public static DirectoryListing Failure(string rootId, string path, FsErrorKind error, string? message) =>
        new() { RootId = rootId, Path = path, Ok = false, Error = error, Message = message };
}

public sealed class WalkOptions
{
    /// <summary>Directory names that are not descended into (exact, case-insensitive).</summary>
    public IReadOnlyCollection<string> Exclusions { get; init; } = [];

    /// <summary>Read file sizes and dates (one extra browser call per file).</summary>
    public bool IncludeMetadata { get; init; } = true;

    /// <summary>Entries per batch returned to .NET.</summary>
    public int BatchSize { get; init; } = 2000;

    /// <summary>Directories read concurrently.</summary>
    public int Concurrency { get; init; } = 6;

    /// <summary>Stop after this many entries (0 = no limit).</summary>
    public int MaxEntries { get; init; }
}

public sealed class WalkBatch
{
    public IReadOnlyList<FileEntry> Entries { get; init; } = [];
    public int DirectoriesVisited { get; init; }

    /// <summary>Directories that could not be read in this batch (paths, capped).</summary>
    public IReadOnlyList<string> ErrorPaths { get; init; } = [];
    public int ErrorCount { get; init; }

    /// <summary>Directories that were skipped because of exclusions.</summary>
    public int Excluded { get; init; }

    /// <summary>Directories with no entries (reported as they are found).</summary>
    public IReadOnlyList<string> EmptyDirectories { get; init; } = [];

    public bool Done { get; init; }

    /// <summary>The walk stopped at <see cref="WalkOptions.MaxEntries"/>.</summary>
    public bool Truncated { get; init; }
}

public sealed class TextReadResult
{
    public bool Ok { get; init; }
    public FsErrorKind Error { get; init; }
    public string? Message { get; init; }
    public string Text { get; init; } = "";
    public long Size { get; init; }
    public long ModifiedMs { get; init; }

    /// <summary>Only the first maxBytes were decoded.</summary>
    public bool Truncated { get; init; }

    /// <summary>The file looks binary (NUL bytes in its first 8 KB); Text is empty.</summary>
    public bool Binary { get; init; }

    public string Encoding { get; init; } = "UTF-8";
}

public sealed class ObjectUrlResult
{
    public bool Ok { get; init; }
    public string? Url { get; init; }
    public string? MimeType { get; init; }
    public long Size { get; init; }
    public long ModifiedMs { get; init; }
    public FsErrorKind Error { get; init; }
    public string? Message { get; init; }
}
