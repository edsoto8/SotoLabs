using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public sealed record AddressTarget(string RootId, string Path);

/// <summary>
/// Interprets what the user types in the address bar. The first segment may name a mounted
/// location ("Projects/SotoLabs/src"); otherwise the text is relative to the current folder
/// ("src/Pages", "../docs", "/" for the location root). Results never leave a mounted root.
/// </summary>
public static class AddressResolver
{
    public static AddressTarget? Resolve(string text, IReadOnlyList<MountedLocation> mounts, string currentRootId, string currentPath, out string? error)
    {
        error = null;
        var trimmed = text.Trim().Replace('\\', '/');
        if (trimmed.Length == 0)
        {
            error = "Type a path, for example Projects/src.";
            return null;
        }

        // Absolute OS paths can't be resolved: browsers never reveal where a folder lives on disk.
        if (trimmed.Length >= 2 && trimmed[1] == ':' || trimmed == "~" || trimmed.StartsWith("~/") || trimmed.StartsWith("//"))
        {
            error = "Browsers don't expose disk paths. Start with a location name, e.g. " + (mounts.FirstOrDefault()?.DisplayName ?? "Documents") + "/…";
            return null;
        }

        var first = trimmed.TrimStart('/').Split('/')[0];
        var mount = MatchMount(first, mounts);
        if (mount is not null)
        {
            var rest = trimmed.TrimStart('/')[first.Length..];
            var path = EntryPath.Normalize(rest);
            if (path is null)
            {
                error = "That path goes above the location's root, which isn't accessible.";
                return null;
            }

            return new AddressTarget(mount.Id, path);
        }

        if (currentRootId.Length == 0)
        {
            error = $"No location named \"{first}\".";
            return null;
        }

        var combined = trimmed.StartsWith('/') ? trimmed : EntryPath.Combine(currentPath, trimmed);
        var normalized = EntryPath.Normalize(combined);
        if (normalized is null)
        {
            error = "That path goes above the location's root, which isn't accessible.";
            return null;
        }

        return new AddressTarget(currentRootId, normalized);
    }

    public static MountedLocation? MatchMount(string name, IReadOnlyList<MountedLocation> mounts) =>
        mounts.FirstOrDefault(m => string.Equals(m.DisplayName, name, StringComparison.OrdinalIgnoreCase))
        ?? mounts.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Splits typed text into the folder to list for suggestions and the partial last segment.
    /// "Projects/sot" → (Projects root, "", "sot"); "Pro" → (null, null, "Pro") meaning "suggest locations".
    /// </summary>
    public static (AddressTarget? Folder, string Partial) SuggestionContext(string text, IReadOnlyList<MountedLocation> mounts,
        string currentRootId, string currentPath)
    {
        var t = text.Replace('\\', '/');
        var slash = t.LastIndexOf('/');
        if (slash < 0)
        {
            // Bare word: locations, plus children of the current folder.
            return (currentRootId.Length > 0 ? new AddressTarget(currentRootId, currentPath) : null, t);
        }

        var folderText = t[..slash];
        var partial = t[(slash + 1)..];
        if (folderText.Length == 0) return (currentRootId.Length > 0 ? new AddressTarget(currentRootId, "") : null, partial);
        var folder = Resolve(folderText, mounts, currentRootId, currentPath, out _);
        return (folder, partial);
    }
}
