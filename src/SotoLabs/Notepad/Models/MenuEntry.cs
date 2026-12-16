namespace SotoLabs.Notepad.Models;

/// <summary>An item in a menu, context menu or submenu.</summary>
public sealed record MenuEntry
{
    public string Label { get; init; } = "";

    /// <summary>Command name (see NotepadCommands) or a menu-specific action key.</summary>
    public string? Command { get; init; }

    /// <summary>Optional value passed with the command (document id, encoding, ...).</summary>
    public string? Argument { get; init; }

    public string? Shortcut { get; init; }
    public bool Enabled { get; init; } = true;

    /// <summary>null: not checkable; true/false: check state.</summary>
    public bool? Checked { get; init; }

    /// <summary>Checkable items in a group render as radio items.</summary>
    public bool IsRadio { get; init; }

    public bool IsSeparator { get; init; }

    /// <summary>Tooltip / accessible description, e.g. why an item is disabled.</summary>
    public string? Hint { get; init; }

    public IReadOnlyList<MenuEntry>? Children { get; init; }

    public bool HasChildren => Children is { Count: > 0 };

    public bool IsInteractive => !IsSeparator && Enabled;

    public static MenuEntry Separator { get; } = new() { IsSeparator = true };
}

/// <summary>A floating menu at a viewport position.</summary>
public sealed record MenuPopup(IReadOnlyList<MenuEntry> Entries, double X, double Y, bool OpenUpward = false, string Label = "Menu");
