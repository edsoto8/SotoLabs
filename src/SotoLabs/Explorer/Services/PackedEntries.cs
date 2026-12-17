using System.Runtime.InteropServices;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>
/// Decodes the compact form entries cross the JS boundary in: names joined by '\0' (no file name
/// can contain NUL), kinds as a string of 'd'/'f', and metadata as little-endian Float64 pairs
/// (size, modified ms) where NaN means "not loaded" and a negative size means "read failed".
/// One string and one byte array per batch is far cheaper than thousands of JSON objects.
/// </summary>
public static class PackedEntries
{
    public static string[] SplitNames(string packed) =>
        packed.Length == 0 ? [] : packed.Split('\0');

    public static ReadOnlySpan<double> Doubles(byte[]? bytes) =>
        bytes is null || bytes.Length < 8 ? [] : MemoryMarshal.Cast<byte, double>(bytes.AsSpan(0, bytes.Length / 8 * 8));

    /// <summary>Entries of one directory: names are plain names.</summary>
    public static List<FileEntry> FromListing(string rootId, string parentPath, string names, string kinds)
    {
        var split = SplitNames(names);
        var result = new List<FileEntry>(split.Length);
        for (var i = 0; i < split.Length && i < kinds.Length; i++)
        {
            // A name containing a separator would let an entry pose as a deeper path; browsers never return one.
            if (!EntryPath.IsValidName(split[i])) continue;
            result.Add(new FileEntry(rootId, parentPath, split[i], kinds[i] == 'd'));
        }

        return result;
    }

    /// <summary>Entries of a walk: names are paths relative to the root.</summary>
    public static List<FileEntry> FromWalk(string rootId, string names, string kinds, byte[]? meta)
    {
        var split = SplitNames(names);
        var values = Doubles(meta);
        var result = new List<FileEntry>(split.Length);
        string? lastParent = null;
        var lastParentValid = false;
        for (var i = 0; i < split.Length && i < kinds.Length; i++)
        {
            var path = split[i];
            var slash = path.LastIndexOf('/');
            var name = slash < 0 ? path : path[(slash + 1)..];
            if (!EntryPath.IsValidName(name)) continue;
            var parent = slash < 0 ? "" : path[..slash];
            if (parent.Length > 0)
            {
                // Every folder segment must be a valid name too, so no entry can pose as lying outside the root
                // ("../x") or inside a folder the listing would hide. Entries of one folder arrive together.
                if (parent != lastParent)
                {
                    lastParent = parent;
                    lastParentValid = EntryPath.Segments(parent).All(EntryPath.IsValidName);
                }

                if (!lastParentValid) continue;
            }

            var entry = new FileEntry(rootId, parent, name, kinds[i] == 'd');
            if (!entry.IsDirectory && values.Length >= (i + 1) * 2) Apply(entry, values[i * 2], values[i * 2 + 1]);
            result.Add(entry);
        }

        return result;
    }

    public static void Apply(FileEntry entry, double size, double modified)
    {
        if (double.IsNaN(size)) return;
        if (size < 0)
        {
            entry.MetadataError = true;
            return;
        }

        entry.Size = (long)size;
        if (!double.IsNaN(modified)) entry.ModifiedMs = (long)modified;
    }
}
