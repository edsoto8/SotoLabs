using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// The locations the user authorized. Handles live in fs.js / IndexedDB; this service keeps the
/// C# view (id, name, status) and implements add, reconnect, repair and remove.
/// </summary>
public sealed class MountService(BrowserFileSystemService fs)
{
    private readonly List<MountedLocation> mounts = [];

    public IReadOnlyList<MountedLocation> All => mounts;

    public IEnumerable<MountedLocation> Connected => mounts.Where(m => m.IsAvailable);

    public string? LastError { get; private set; }

    public event Action? Changed;

    public MountedLocation? Find(string? id) => id is null ? null : mounts.FirstOrDefault(m => m.Id == id);

    public string NameOf(string rootId) => Find(rootId)?.DisplayName ?? "Unknown location";

    public static MountedLocation FromInfo(MountInfo info) => new()
    {
        Id = info.Id,
        Name = info.Name,
        Label = info.Label,
        Kind = info.Kind == "Snapshot" ? MountKind.Snapshot : MountKind.Handle,
        AddedAt = info.AddedAt,
        SnapshotFiles = info.Files,
        Status = PermissionToStatus(info.Permission),
    };

    public static MountStatus PermissionToStatus(string permission) => permission switch
    {
        "granted" => MountStatus.Unknown, // verified by CheckAsync
        "prompt" => MountStatus.NeedsPermission,
        "denied" => MountStatus.Denied,
        _ => MountStatus.Unavailable,
    };

    /// <summary>Loads stored locations and verifies those with permission. Never prompts.</summary>
    public async Task<bool> RestoreAsync()
    {
        var result = await fs.RestoreMountsAsync();
        LastError = result.Ok ? null : result.Message;
        mounts.Clear();
        foreach (var info in result.Mounts.OrderBy(m => m.AddedAt)) mounts.Add(FromInfo(info));
        foreach (var m in mounts.Where(m => m.Status == MountStatus.Unknown)) m.Status = await fs.CheckMountAsync(m.Id);
        Changed?.Invoke();
        return result.Ok;
    }

    public async Task<(MountedLocation? Mount, PickResult Result)> AddDirectoryAsync() => await AddAsync(await fs.PickDirectoryAsync());

    public async Task<(MountedLocation? Mount, PickResult Result)> AddSnapshotAsync() => await AddAsync(await fs.PickSnapshotAsync());

    /// <summary>Folders dropped on the window (already registered by fs.js).</summary>
    public async Task<List<MountedLocation>> AddDroppedAsync(IEnumerable<MountInfo> infos)
    {
        var added = new List<MountedLocation>();
        foreach (var info in infos)
        {
            var (mount, _) = await AddAsync(new PickResult("ok", info, mounts.Any(m => m.Id == info.Id), true, null));
            if (mount is not null) added.Add(mount);
        }

        return added;
    }

    private async Task<(MountedLocation?, PickResult)> AddAsync(PickResult result)
    {
        if (!result.Ok) return (null, result);
        var existing = Find(result.Mount!.Id);
        if (existing is not null)
        {
            existing.Status = await fs.CheckMountAsync(existing.Id);
            Changed?.Invoke();
            return (existing, result);
        }

        var mount = FromInfo(result.Mount);
        mount.Status = await fs.CheckMountAsync(mount.Id);
        mounts.Add(mount);
        Changed?.Invoke();
        return (mount, result);
    }

    /// <summary>Asks for read permission again. Call from a click or key press only.</summary>
    public async Task<MountStatus> ReconnectAsync(string id)
    {
        var mount = Find(id);
        if (mount is null) return MountStatus.Unavailable;
        var status = await fs.RequestPermissionAsync(id);
        mount.Status = status == MountStatus.Connected ? await fs.CheckMountAsync(id) : status;
        Changed?.Invoke();
        return mount.Status;
    }

    /// <summary>Re-checks one location (e.g. after a folder failed to load).</summary>
    public async Task<MountStatus> CheckAsync(string id)
    {
        var mount = Find(id);
        if (mount is null) return MountStatus.Unavailable;
        var status = await fs.CheckMountAsync(id);
        if (status != mount.Status)
        {
            mount.Status = status;
            Changed?.Invoke();
        }

        return status;
    }

    /// <summary>Repairs a moved or deleted location by picking its folder again; bookmarks keep working.</summary>
    public async Task<PickResult> RelocateAsync(string id)
    {
        var mount = Find(id);
        var result = await fs.RelocateAsync(id);
        if (mount is not null && result.Ok)
        {
            mount.Name = result.Mount!.Name;
            mount.Status = await fs.CheckMountAsync(id);
            Changed?.Invoke();
        }

        return result;
    }

    public async Task RenameAsync(string id, string? label)
    {
        var mount = Find(id);
        if (mount is null) return;
        mount.Label = string.IsNullOrWhiteSpace(label) || label == mount.Name ? null : label.Trim();
        await fs.SetLabelAsync(id, mount.Label);
        Changed?.Invoke();
    }

    /// <summary>Forgets the location (and its handle). Never touches the folder itself.</summary>
    public async Task RemoveAsync(string id)
    {
        mounts.RemoveAll(m => m.Id == id);
        await fs.RemoveMountAsync(id);
        Changed?.Invoke();
    }

    public void Reset()
    {
        mounts.Clear();
        Changed?.Invoke();
    }
}

/// <summary>A recognized project type from the names in a folder (no file is read or executed).</summary>
public sealed record ProjectMarker(string Kind, string Label, string Indicator);

public static class ProjectDetector
{
    private static readonly (Func<string, bool, bool> Match, string Kind, string Label)[] Rules =
    [
        ((n, d) => !d && (n.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)), "dotnet-solution", ".NET solution"),
        ((n, d) => !d && (n.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)), "dotnet-project", ".NET project"),
        ((n, d) => !d && n == "package.json", "node", "Node.js package"),
        ((n, d) => !d && n == "Cargo.toml", "rust", "Rust crate"),
        ((n, d) => !d && (n == "pyproject.toml" || n == "setup.py" || n == "requirements.txt"), "python", "Python project"),
        ((n, d) => !d && n == "go.mod", "go", "Go module"),
        ((n, d) => !d && (n == "pom.xml" || n == "build.gradle" || n == "build.gradle.kts"), "jvm", "Java/Kotlin project"),
        ((n, d) => !d && (n == "Dockerfile" || n == "docker-compose.yml" || n == "compose.yaml" || n == "docker-compose.yaml"), "docker", "Docker"),
        ((n, d) => d && n == ".git", "git", "Git repository"),
        ((n, d) => d && n == ".github", "github", "GitHub workflows"),
        ((n, d) => !d && n.Equals("README.md", StringComparison.OrdinalIgnoreCase), "readme", "README"),
    ];

    public static IReadOnlyList<ProjectMarker> Detect(IEnumerable<FileEntry> entries)
    {
        var found = new List<ProjectMarker>();
        foreach (var e in entries)
        {
            foreach (var (match, kind, label) in Rules)
            {
                if (found.Any(f => f.Kind == kind) || !match(e.Name, e.IsDirectory)) continue;
                found.Add(new ProjectMarker(kind, label, e.Name));
            }
        }

        return found.OrderBy(f => Array.FindIndex(Rules, r => r.Kind == f.Kind)).ToList();
    }

    /// <summary>True when the folder looks like a project root (anything but a lone README).</summary>
    public static bool IsProjectRoot(IReadOnlyList<ProjectMarker> markers) => markers.Any(m => m.Kind != "readme");
}

/// <summary>Per-extension counts and sizes of a list of entries (status bar and developer tools).</summary>
public static class ExtensionSummary
{
    public sealed record Row(string Extension, int Count, long Bytes);

    public static IReadOnlyList<Row> Summarize(IEnumerable<FileEntry> entries) =>
        entries.Where(e => !e.IsDirectory)
            .GroupBy(e => e.Extension.Length == 0 ? "(none)" : e.Extension)
            .Select(g => new Row(g.Key, g.Count(), g.Sum(e => e.Size ?? 0)))
            .OrderByDescending(r => r.Count).ThenBy(r => r.Extension, StringComparer.Ordinal)
            .ToList();
}
