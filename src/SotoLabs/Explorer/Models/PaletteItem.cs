using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Models;

/// <summary>One row of the command palette or Quick Open.</summary>
public sealed class PaletteItem
{
    public required string Title { get; init; }
    public string? Detail { get; init; }
    public string? Meta { get; init; }
    public string Group { get; init; } = "";
    public string Icon { get; init; } = "command";
    public string? IconClass { get; init; }
    public string? Shortcut { get; init; }
    public IReadOnlyList<MatchRange>? Ranges { get; init; }
    public bool Disabled { get; init; }
    public int Score { get; init; }

    /// <summary>Command id when the item runs a command.</summary>
    public string? CommandId { get; init; }

    /// <summary>Target when the item opens a file or folder.</summary>
    public EntryRef? Target { get; init; }

    public Bookmark? Bookmark { get; init; }

    /// <summary>Any other action.</summary>
    public Func<Task>? Action { get; init; }
}
