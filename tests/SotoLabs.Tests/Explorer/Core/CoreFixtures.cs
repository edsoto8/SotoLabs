using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Core;

/// <summary>In-memory fixtures for the explorer core tests. Nothing here touches a real disk.</summary>
internal static class CoreFixtures
{
    public const long BaseTime = 1_765_000_000_000; // Dec 2025

    /// <summary>Names that try to break out of plain-text rendering or path handling.</summary>
    public static readonly string[] MaliciousNames =
    [
        "<script>alert(1)<\u2215script>.txt", // U+2215 DIVISION SLASH looks like '/', but is an ordinary character
        "\"quoted\" 'name'.txt",
        "evil\u202Etxt.exe", // RTL override: displays as "evilexe.txt"
        "<img src=x onerror=alert(1)>.png",
        "javascript:alert(1)",
        "${7*7}{{7*7}}.txt",
        "名前 ünïcødé 🚀.txt",
        new string('a', 255),
        " leading and trailing spaces ",
    ];

    /// <summary>A small project tree in location "dev" and a second location "docs".</summary>
    public static InMemoryFileSystem Workspace()
    {
        var fs = new InMemoryFileSystem();
        fs.AddFile("dev", "Projects/SotoLabs/src/Program.cs", "class Program { }", BaseTime, size: 100)
            .AddFile("dev", "Projects/SotoLabs/src/App.razor", "<h1>Hi</h1>", BaseTime + 1, size: 200)
            .AddFile("dev", "Projects/SotoLabs/README.md", "# SotoLabs", BaseTime + 2, size: 300)
            .AddFile("dev", "Projects/SotoLabs/.gitignore", "bin/", BaseTime + 3, size: 4)
            .AddDirectory("dev", "Projects/SotoLabs/docs")
            .AddFile("dev", "Projects/Other/notes.txt", "notes", BaseTime)
            .AddFile("dev", "top.txt", "top", BaseTime)
            .AddDirectory("dev", "Denied")
            .Deny("dev", "Denied")
            .AddFile("docs", "letter.txt", "dear reader", BaseTime);
        return fs;
    }

    public static MountedLocation Mount(string id, string? name = null, MountStatus status = MountStatus.Connected, string? label = null,
        MountKind kind = MountKind.Handle) =>
        new() { Id = id, Name = name ?? id, Status = status, Label = label, Kind = kind };

    public static FileEntry File(string name, string parent = "", string root = "r", long? size = null, long? modified = null) =>
        new(root, parent, name, isDirectory: false) { Size = size, ModifiedMs = modified };

    public static FileEntry Dir(string name, string parent = "", string root = "r") => new(root, parent, name, isDirectory: true);

    /// <summary>A pane showing five files a.txt … e.txt (sorted by name), cursor on the first.</summary>
    public static PaneState PaneWith(params string[] names)
    {
        var pane = new PaneState();
        pane.SetItems((names.Length == 0 ? ["a.txt", "b.txt", "c.txt", "d.txt", "e.txt"] : names).Select(n => File(n)), showHidden: true);
        return pane;
    }

    /// <summary>Walks up from the test binaries to the repository root (the folder holding SotoLabs.slnx).</summary>
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(Path.Combine(dir.FullName, "SotoLabs.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (SotoLabs.slnx) not found.");
    }
}
