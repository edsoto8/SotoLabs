namespace SotoLabs.Explorer.Models;

/// <summary>
/// Relative paths inside a mounted location. A path is '/'-separated, has no leading or trailing
/// slash, and "" is the location's root. Browsers never expose absolute operating-system paths,
/// so every entry is identified by (mounted root id, relative path).
/// </summary>
public static class EntryPath
{
    public const string Root = "";

    /// <summary>
    /// Normalizes user-typed or stored paths: accepts '\' and '/', collapses repeated separators,
    /// drops "." segments and resolves ".." against earlier segments. Returns null when the path
    /// would climb above the mounted root or contains characters no file name can hold.
    /// </summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrEmpty(path)) return Root;
        if (path.Contains('\0')) return null;
        var segments = new List<string>();
        foreach (var raw in path.Replace('\\', '/').Split('/'))
        {
            var segment = raw;
            if (segment.Length == 0 || segment == ".") continue;
            if (segment == "..")
            {
                if (segments.Count == 0) return null;
                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        return string.Join('/', segments);
    }

    /// <summary>True for a name the browser could return for a single directory entry.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name != "." && name != ".." && name.IndexOfAny(['/', '\\', '\0']) < 0;

    public static string Combine(string parent, string name) =>
        parent.Length == 0 ? name : name.Length == 0 ? parent : parent + "/" + name;

    public static string Parent(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? Root : path[..i];
    }

    public static string Name(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? path : path[(i + 1)..];
    }

    public static string[] Segments(string path) =>
        path.Length == 0 ? [] : path.Split('/');

    /// <summary>Lower-case extension without the dot; "" for none. Dot-files like ".gitignore" have no extension.</summary>
    public static string Extension(string name)
    {
        var i = name.LastIndexOf('.');
        return i <= 0 || i == name.Length - 1 ? "" : name[(i + 1)..].ToLowerInvariant();
    }

    public static string WithoutExtension(string name)
    {
        var i = name.LastIndexOf('.');
        return i <= 0 ? name : name[..i];
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="ancestor"/> or lies inside it.</summary>
    public static bool IsWithin(string path, string ancestor) =>
        ancestor.Length == 0 || path == ancestor || path.StartsWith(ancestor + "/", StringComparison.Ordinal);

    /// <summary>Display form "Location/sub/dir" used by the address bar and copied paths.</summary>
    public static string Display(string rootName, string path) =>
        path.Length == 0 ? rootName : rootName + "/" + path;
}
