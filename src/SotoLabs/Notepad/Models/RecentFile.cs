namespace SotoLabs.Notepad.Models;

/// <summary>An entry in File › Recent files.</summary>
public sealed class RecentFile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>True when the browser stored a file handle that can reopen the file directly.</summary>
    public bool HasHandle { get; set; }
}
