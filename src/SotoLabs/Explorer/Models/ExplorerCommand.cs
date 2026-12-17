namespace SotoLabs.Explorer.Models;

/// <summary>Where a key binding applies, matched against the focused region (data-region).</summary>
public static class CommandContext
{
    /// <summary>Anywhere in the workspace (not inside text fields unless AllowInInputs).</summary>
    public const string Global = "global";

    /// <summary>The file list / grid / columns of a pane.</summary>
    public const string List = "list";

    /// <summary>The sidebar tree (favorites, locations, folders).</summary>
    public const string Sidebar = "sidebar";

    public const string Preview = "preview";
    public const string QuickLook = "quicklook";

    public static readonly string[] All = [Global, List, Sidebar, Preview, QuickLook];

    public static string Describe(string context) => context switch
    {
        List => "File list",
        Sidebar => "Sidebar",
        Preview => "Preview pane",
        QuickLook => "Quick Look",
        _ => "Anywhere",
    };
}

/// <summary>
/// One action of the application. Every shortcut, palette entry, toolbar button and context-menu
/// item runs a command, so they always behave the same way.
/// </summary>
public sealed class ExplorerCommand
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Description { get; init; } = "";
    public string Category { get; init; } = "General";

    /// <summary>Default combos on Windows and Linux ("mod" = Ctrl). The first is shown in menus.</summary>
    public IReadOnlyList<string> Keys { get; init; } = [];

    /// <summary>Default combos on macOS ("mod" = ⌘); null means the same as <see cref="Keys"/>.</summary>
    public IReadOnlyList<string>? MacKeys { get; init; }

    public string Context { get; init; } = CommandContext.Global;

    /// <summary>The shortcut also works while typing in a text field (Ctrl+K, Ctrl+P, F-keys...).</summary>
    public bool AllowInInputs { get; init; }

    /// <summary>
    /// The command moves focus into a text field (search box, address bar, palette). Letters typed
    /// before that focus arrives are held and delivered to the field instead of the file list.
    /// </summary>
    public bool FocusesInput { get; init; }

    /// <summary>Only bound when Vim navigation mode is on.</summary>
    public bool Vim { get; init; }

    /// <summary>Listed in the command palette.</summary>
    public bool InPalette { get; init; } = true;

    /// <summary>Extra words the palette matches ("tree" for Toggle sidebar...).</summary>
    public string? Keywords { get; init; }

    public Func<bool>? IsAvailable { get; init; }

    public required Func<CommandInvocation, Task> Execute { get; init; }

    public bool Available => IsAvailable?.Invoke() ?? true;

    public IReadOnlyList<string> DefaultKeys(bool isMac) => isMac ? MacKeys ?? Keys : Keys;
}

/// <summary>Where a command was invoked from.</summary>
public sealed record CommandInvocation(string Source, string? Region = null, int Pane = -1, string? Argument = null)
{
    public static readonly CommandInvocation Palette = new("palette");
    public static readonly CommandInvocation Button = new("button");
}
