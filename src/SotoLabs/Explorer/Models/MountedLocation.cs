namespace SotoLabs.Explorer.Models;

/// <summary>How a location was added.</summary>
public enum MountKind
{
    /// <summary>A live directory handle from showDirectoryPicker (read permission only).</summary>
    Handle,

    /// <summary>
    /// A snapshot built from files chosen through &lt;input webkitdirectory&gt;: a fixed list of
    /// files captured at selection time, not live access. Lost when the page is closed.
    /// </summary>
    Snapshot,
}

public enum MountStatus
{
    /// <summary>Not checked yet.</summary>
    Unknown,

    /// <summary>Readable now.</summary>
    Connected,

    /// <summary>The handle is stored but the browser needs the user to grant read access again.</summary>
    NeedsPermission,

    /// <summary>The user or browser denied access.</summary>
    Denied,

    /// <summary>The folder was moved, deleted or is on a disconnected drive.</summary>
    Unavailable,
}

/// <summary>A directory the user explicitly made available. Handles stay in JavaScript; C# sees only the id.</summary>
public sealed class MountedLocation
{
    public required string Id { get; init; }

    /// <summary>The folder's own name as the browser reports it.</summary>
    public required string Name { get; set; }

    /// <summary>Optional user-chosen display name.</summary>
    public string? Label { get; set; }

    public MountKind Kind { get; init; }

    public MountStatus Status { get; set; } = MountStatus.Unknown;

    public long AddedAt { get; init; }

    /// <summary>For snapshots: how many files were captured.</summary>
    public int SnapshotFiles { get; init; }

    public string DisplayName => string.IsNullOrWhiteSpace(Label) ? Name : Label!;

    public bool IsAvailable => Status == MountStatus.Connected;

    public string StatusText => Status switch
    {
        MountStatus.Connected => Kind == MountKind.Snapshot ? "Snapshot (selected files)" : "Connected (read-only)",
        MountStatus.NeedsPermission => "Permission needed — reconnect",
        MountStatus.Denied => "Access denied",
        MountStatus.Unavailable => "Unavailable (moved, deleted or disconnected)",
        _ => "Checking…",
    };
}

/// <summary>What JS reports about a stored mount.</summary>
public sealed record MountInfo(string Id, string Name, string Kind, string Permission, long AddedAt, int Files, string? Label);
