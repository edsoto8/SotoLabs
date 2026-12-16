namespace SotoLabs.Explorer.Models;

/// <summary>
/// One file or directory as reported by the browser. Only metadata browsers actually expose is
/// modelled: name, kind, size and last-modified time (files only). Creation time, owner,
/// permissions and attributes are not available through the File System Access API and are
/// never invented. Size and Modified stay null until loaded (they are fetched lazily).
/// </summary>
public sealed class FileEntry
{
    public FileEntry(string rootId, string parentPath, string name, bool isDirectory)
    {
        RootId = rootId;
        ParentPath = parentPath;
        Name = name;
        IsDirectory = isDirectory;
        Extension = isDirectory ? "" : EntryPath.Extension(name);
        Kind = isDirectory ? FileKind.Folder : FileKinds.FromExtension(Extension, name);
    }

    public string RootId { get; }
    public string ParentPath { get; }
    public string Name { get; }
    public bool IsDirectory { get; }
    public string Extension { get; }
    public FileKind Kind { get; }

    /// <summary>Bytes; null for directories or before metadata loads.</summary>
    public long? Size { get; set; }

    /// <summary>Unix milliseconds; null for directories or before metadata loads.</summary>
    public long? ModifiedMs { get; set; }

    /// <summary>Set when reading metadata failed (e.g. the file vanished).</summary>
    public bool MetadataError { get; set; }

    public string Path => EntryPath.Combine(ParentPath, Name);

    public bool IsHidden => Name.StartsWith('.');

    public DateTimeOffset? Modified => ModifiedMs is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    public EntryRef Ref => new(RootId, Path, IsDirectory);

    public override string ToString() => $"{RootId}:{Path}";
}

/// <summary>A stable reference to an entry: mounted root id plus relative path.</summary>
public readonly record struct EntryRef(string RootId, string Path, bool IsDirectory)
{
    public string Name => EntryPath.Name(Path);
    public string ParentPath => EntryPath.Parent(Path);
}
