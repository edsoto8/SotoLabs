namespace SotoLabs.Notepad.Services;

/// <summary>Names of commands that menus, shortcuts and the editor can invoke.</summary>
public static class NotepadCommands
{
    public const string NewTab = "newTab";
    public const string NewWindow = "newWindow";
    public const string Open = "open";
    public const string Save = "save";
    public const string SaveAs = "saveAs";
    public const string SaveAll = "saveAll";
    public const string DownloadCopy = "downloadCopy";
    public const string Print = "print";
    public const string CloseTab = "closeTab";
    public const string CloseAllTabs = "closeAllTabs";
    public const string CloseOtherTabs = "closeOtherTabs";
    public const string ReopenClosedTab = "reopenClosedTab";
    public const string Undo = "undo";
    public const string Redo = "redo";
    public const string Cut = "cut";
    public const string Copy = "copy";
    public const string Paste = "paste";
    public const string Delete = "delete";
    public const string Find = "find";
    public const string FindNext = "findNext";
    public const string FindPrevious = "findPrevious";
    public const string Replace = "replace";
    public const string GoToLine = "goToLine";
    public const string SelectAll = "selectAll";
    public const string TimeDate = "timeDate";
    public const string ZoomIn = "zoomIn";
    public const string ZoomOut = "zoomOut";
    public const string ZoomReset = "zoomReset";
    public const string WordWrap = "wordWrap";
    public const string StatusBar = "statusBar";
    public const string NextTab = "nextTab";
    public const string PreviousTab = "previousTab";
    public const string Settings = "settings";
    public const string FocusMenu = "focusMenu";
}

/// <summary>A key combination. "Mod" is Ctrl on Windows/Linux and ⌘ on macOS.</summary>
public sealed record Shortcut(string Combo, string Command, bool EditorOnly = false);

/// <summary>
/// The single source of truth for keyboard shortcuts: the browser module receives this table
/// and intercepts only these combinations; menus display them with <see cref="Format"/>.
/// Native editing keys (Ctrl+X/C/V/A, Delete) are left to the textarea; undo/redo inside the
/// editor are routed to the document's own history (see editor.js).
/// </summary>
public static class KeyboardShortcuts
{
    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new("mod+n", NotepadCommands.NewTab),
        new("mod+shift+n", NotepadCommands.NewWindow),
        new("mod+o", NotepadCommands.Open),
        new("mod+s", NotepadCommands.Save),
        new("mod+shift+s", NotepadCommands.SaveAs),
        new("mod+alt+s", NotepadCommands.SaveAll),
        new("mod+p", NotepadCommands.Print),
        new("mod+w", NotepadCommands.CloseTab),
        new("mod+shift+t", NotepadCommands.ReopenClosedTab),
        new("mod+z", NotepadCommands.Undo, EditorOnly: true),
        new("mod+y", NotepadCommands.Redo, EditorOnly: true),
        new("mod+shift+z", NotepadCommands.Redo, EditorOnly: true),
        new("mod+f", NotepadCommands.Find),
        new("f3", NotepadCommands.FindNext),
        new("shift+f3", NotepadCommands.FindPrevious),
        new("mod+h", NotepadCommands.Replace),
        new("mod+g", NotepadCommands.GoToLine),
        new("f5", NotepadCommands.TimeDate),
        new("mod+=", NotepadCommands.ZoomIn),
        new("mod++", NotepadCommands.ZoomIn),
        new("mod+shift+=", NotepadCommands.ZoomIn),
        new("mod+shift++", NotepadCommands.ZoomIn),
        new("mod+-", NotepadCommands.ZoomOut),
        new("mod+shift+_", NotepadCommands.ZoomOut),
        new("mod+0", NotepadCommands.ZoomReset),
        new("mod+tab", NotepadCommands.NextTab),
        new("mod+shift+tab", NotepadCommands.PreviousTab),
        new("alt+pagedown", NotepadCommands.NextTab),
        new("alt+pageup", NotepadCommands.PreviousTab),
        new("f10", NotepadCommands.FocusMenu),
    ];

    /// <summary>Shortcut text shown in menus for commands the browser does not handle natively.</summary>
    private static readonly Dictionary<string, string> DisplayCombos = new()
    {
        [NotepadCommands.NewTab] = "mod+n",
        [NotepadCommands.NewWindow] = "mod+shift+n",
        [NotepadCommands.Open] = "mod+o",
        [NotepadCommands.Save] = "mod+s",
        [NotepadCommands.SaveAs] = "mod+shift+s",
        [NotepadCommands.SaveAll] = "mod+alt+s",
        [NotepadCommands.Print] = "mod+p",
        [NotepadCommands.CloseTab] = "mod+w",
        [NotepadCommands.ReopenClosedTab] = "mod+shift+t",
        [NotepadCommands.Undo] = "mod+z",
        [NotepadCommands.Redo] = "mod+y",
        [NotepadCommands.Cut] = "mod+x",
        [NotepadCommands.Copy] = "mod+c",
        [NotepadCommands.Paste] = "mod+v",
        [NotepadCommands.Delete] = "del",
        [NotepadCommands.Find] = "mod+f",
        [NotepadCommands.FindNext] = "f3",
        [NotepadCommands.FindPrevious] = "shift+f3",
        [NotepadCommands.Replace] = "mod+h",
        [NotepadCommands.GoToLine] = "mod+g",
        [NotepadCommands.SelectAll] = "mod+a",
        [NotepadCommands.TimeDate] = "f5",
        [NotepadCommands.ZoomIn] = "mod+plus",
        [NotepadCommands.ZoomOut] = "mod+minus",
        [NotepadCommands.ZoomReset] = "mod+0",
        [NotepadCommands.NextTab] = "mod+tab",
        [NotepadCommands.PreviousTab] = "mod+shift+tab",
    };

    public static string? DisplayFor(string command, bool isMac) =>
        DisplayCombos.TryGetValue(command, out var combo) ? Format(combo, isMac) : null;

    /// <summary>Formats "mod+shift+s" as "Ctrl+Shift+S" or "⇧⌘S".</summary>
    public static string Format(string combo, bool isMac)
    {
        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries);
        var key = parts[^1];
        var mods = parts[..^1];
        var keyText = key switch
        {
            "plus" => "Plus",
            "minus" => "Minus",
            "=" => "Plus",
            "-" => "Minus",
            "del" => isMac ? "⌦" : "Del",
            "tab" => "Tab",
            "pagedown" => "Page Down",
            "pageup" => "Page Up",
            _ => key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key[1..],
        };

        if (isMac)
        {
            var symbols = string.Concat(mods.Select(m => m switch
            {
                "ctrl" => "⌃",
                "alt" => "⌥",
                "shift" => "⇧",
                "mod" => "⌘",
                _ => m,
            }).OrderBy(s => s switch { "⌃" => 0, "⌥" => 1, "⇧" => 2, _ => 3 }));
            return symbols + (keyText is "Plus" ? "+" : keyText is "Minus" ? "−" : keyText);
        }

        var names = mods.Select(m => m switch
        {
            "mod" or "ctrl" => "Ctrl",
            "alt" => "Alt",
            "shift" => "Shift",
            _ => m,
        }).OrderBy(n => n switch { "Ctrl" => 0, "Alt" => 1, "Shift" => 2, _ => 3 });
        return string.Join("+", names.Append(keyText));
    }
}
