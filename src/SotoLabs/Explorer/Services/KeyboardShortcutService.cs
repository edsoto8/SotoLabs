using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>A resolved key binding sent to keys.js.</summary>
public sealed record KeyBinding(string Combo, string Command, string Context, bool AllowInInputs, bool FocusesInput = false);

public sealed record ShortcutConflict(string Combo, string Context, IReadOnlyList<string> Commands);

/// <summary>
/// Turns command defaults plus user overrides into the binding table used by the browser, formats
/// combos for display, and detects conflicts. Combo grammar: modifiers in the order
/// mod, ctrl (macOS only), alt, shift, then the key, joined by '+'; "mod" is Ctrl on Windows/Linux
/// and ⌘ on macOS; keys are KeyboardEvent.key values in lower case ("arrowdown", "pagedown",
/// "space", "f5", "a", "?"); sequences are separated by a space ("g g"). Shift is dropped for
/// symbol keys ("?" not "shift+?") because it is implied by the character.
/// </summary>
public sealed class KeyboardShortcutService
{
    /// <summary>Shortcuts browsers usually keep for themselves outside full screen.</summary>
    public static readonly IReadOnlySet<string> BrowserReserved = new HashSet<string>(StringComparer.Ordinal)
    {
        "mod+t", "mod+w", "mod+n", "mod+shift+n", "mod+shift+t", "mod+shift+w", "mod+tab", "mod+shift+tab",
        "ctrl+tab", "ctrl+shift+tab", "mod+q", "mod+pagedown", "mod+pageup", "alt+f4", "mod+shift+q", "mod+h", "mod+m",
        "mod+1", "mod+2", "mod+3", "mod+4", "mod+5", "mod+6", "mod+7", "mod+8", "mod+9",
    };

    public static readonly IReadOnlySet<string> ReservedOnMac = new HashSet<string>(StringComparer.Ordinal)
    {
        "mod+shift+3", "mod+shift+4", "mod+shift+5", "mod+space", "mod+alt+space", "mod+h", "mod+m", "mod+q", "mod+tab",
    };

    /// <summary>Builds the binding table: defaults, replaced per command by user overrides.</summary>
    public IReadOnlyList<KeyBinding> BuildBindings(IEnumerable<ExplorerCommand> commands, IReadOnlyDictionary<string, List<string>> overrides,
        bool isMac, bool vimMode)
    {
        var bindings = new List<KeyBinding>();
        foreach (var command in commands)
        {
            if (command.Vim && !vimMode) continue;
            var custom = overrides.ContainsKey(command.Id);
            foreach (var combo in KeysFor(command, overrides, isMac))
            {
                var normalized = ForPlatform(Normalize(combo), isMac);
                if (normalized is null) continue;
                // Default Vim-style keys (bare letters, "/" and sequences) only apply in Vim mode so
                // they never steal type-to-find; keys the user assigned always apply.
                if (!vimMode && !custom && IsVimCombo(normalized)) continue;
                bindings.Add(new KeyBinding(normalized, command.Id, command.Context, command.AllowInInputs, command.FocusesInput));
            }
        }

        return bindings;
    }

    /// <summary>
    /// The combo for a key event, matching keys.js <c>comboOf</c>: Ctrl (⌘ on macOS) is "mod",
    /// Alt/Option letters and digits use the physical key, Shift is dropped for symbols.
    /// Returns null for a lone modifier.
    /// </summary>
    public static string? FromKeyEvent(string key, string? code, bool ctrl, bool alt, bool shift, bool meta, bool isMac)
    {
        if (key is "Shift" or "Control" or "Alt" or "Meta" or "AltGraph" or "Dead" or "Unidentified" || key.Length == 0) return null;
        var parts = new List<string>();
        var mod = isMac ? meta : ctrl;
        if (mod) parts.Add("mod");
        if (isMac && ctrl) parts.Add("ctrl");
        if (alt) parts.Add("alt");
        code ??= "";
        if ((alt || mod) && (code.StartsWith("Key", StringComparison.Ordinal) || code.StartsWith("Digit", StringComparison.Ordinal))
            && !(key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])))
        {
            key = code.StartsWith("Key", StringComparison.Ordinal) ? code[3..] : code[5..];
        }

        key = key switch
        {
            " " or "Spacebar" => "space",
            "Esc" => "escape",
            _ => key,
        };
        key = key.ToLowerInvariant();
        // Same test as keys.js (/[a-z0-9]/): only ASCII letters and digits keep Shift, so "Ö" is "ö".
        var symbol = key.Length == 1 && !char.IsAsciiLetterOrDigit(key[0]);
        if (shift && !symbol) parts.Add("shift");
        parts.Add(key);
        return Normalize(string.Join('+', parts));
    }

    /// <summary>A bare letter, Shift+letter, "/" or a key sequence such as "g g".</summary>
    public static bool IsVimCombo(string normalized)
    {
        if (normalized.Contains(' ')) return true;
        if (normalized == "/") return true;
        var key = normalized.StartsWith("shift+", StringComparison.Ordinal) ? normalized[6..] : normalized;
        return key.Length == 1 && char.IsLetter(key[0]);
    }

    public static IReadOnlyList<string> KeysFor(ExplorerCommand command, IReadOnlyDictionary<string, List<string>> overrides, bool isMac) =>
        overrides.TryGetValue(command.Id, out var custom) ? custom : command.DefaultKeys(isMac);

    /// <summary>Two commands with the same combo in the same context. A list binding overriding a global one is intentional and not reported.</summary>
    public IReadOnlyList<ShortcutConflict> FindConflicts(IEnumerable<KeyBinding> bindings) =>
        bindings.GroupBy(b => (b.Combo, b.Context))
            .Where(g => g.Select(b => b.Command).Distinct().Count() > 1)
            .Select(g => new ShortcutConflict(g.Key.Combo, g.Key.Context, g.Select(b => b.Command).Distinct().ToList()))
            .ToList();

    /// <summary>Commands (other than <paramref name="exceptCommand"/>) already using a combo in an overlapping context.</summary>
    public IReadOnlyList<string> ConflictsWith(IEnumerable<KeyBinding> bindings, string combo, string context, string exceptCommand)
    {
        var normalized = Normalize(combo);
        return bindings.Where(b => b.Combo == normalized && b.Command != exceptCommand
                                   && (b.Context == context || b.Context == CommandContext.Global || context == CommandContext.Global))
            .Select(b => b.Command).Distinct().ToList();
    }

    /// <summary>Off macOS there is no separate Ctrl: "ctrl+x" and "mod+x" are the same key press.</summary>
    public static string? ForPlatform(string? combo, bool isMac)
    {
        if (combo is null || isMac) return combo;
        return string.Join(' ', combo.Split(' ').Select(step =>
        {
            var parts = step.Split('+').ToList();
            if (!parts.Contains("ctrl") || parts.Count == 1) return step;
            parts.Remove("ctrl");
            if (!parts.Contains("mod")) parts.Insert(0, "mod");
            return string.Join('+', parts);
        }));
    }

    public static bool IsReserved(string combo, bool isMac)
    {
        var n = ForPlatform(Normalize(combo), isMac);
        return n is not null && (BrowserReserved.Contains(n) || (isMac && ReservedOnMac.Contains(n)));
    }

    private static readonly string[] ModifierOrder = ["mod", "ctrl", "alt", "shift"];

    /// <summary>Canonical form, or null when the combo is malformed.</summary>
    public static string? Normalize(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) return null;
        var steps = combo.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<string>(steps.Length);
        foreach (var step in steps)
        {
            // "+" itself as a key: "mod++" → ["mod", "+"]
            var parts = step.EndsWith("++") ? [.. step[..^2].Split('+', StringSplitOptions.RemoveEmptyEntries), "+"]
                : step == "+" ? ["+"] : step.Split('+', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            var key = parts[^1] switch
            {
                " " or "spacebar" => "space",
                "esc" => "escape",
                "del" => "delete",
                "up" => "arrowup",
                "down" => "arrowdown",
                "left" => "arrowleft",
                "right" => "arrowright",
                "return" => "enter",
                "pgup" => "pageup",
                "pgdn" => "pagedown",
                // A modifier on its own is not a key ("shift", "mod+", "ctrl").
                "cmd" or "meta" or "command" or "mod" or "control" or "ctrl" or "option" or "opt" or "alt" or "shift" => null,
                var k => k,
            };
            if (key is null) return null;
            var mods = new HashSet<string>();
            foreach (var m in parts[..^1])
            {
                var mod = m switch
                {
                    "cmd" or "meta" or "command" or "mod" => "mod",
                    "ctrl" or "control" => "ctrl",
                    "alt" or "option" or "opt" => "alt",
                    "shift" => "shift",
                    _ => null,
                };
                if (mod is null) return null;
                mods.Add(mod);
            }

            if (key.Length == 1 && !char.IsAsciiLetterOrDigit(key[0])) mods.Remove("shift");
            result.Add(string.Join('+', ModifierOrder.Where(mods.Contains).Append(key)));
        }

        return string.Join(' ', result);
    }

    /// <summary>"mod+shift+f" → "Ctrl+Shift+F" or "⇧⌘F"; sequences → "G then G".</summary>
    public static string Format(string combo, bool isMac)
    {
        var steps = combo.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" then ", steps.Select(s => FormatStep(s, isMac)));
    }

    private static string FormatStep(string step, bool isMac)
    {
        // A trailing "+" is the plus key itself ("+", "mod++"); otherwise "+" separates modifiers.
        string[] parts = step.EndsWith('+')
            ? [.. step[..^1].Split('+', StringSplitOptions.RemoveEmptyEntries), "+"]
            : step.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return step;
        var key = parts[^1];
        var mods = parts[..^1];
        var keyText = key switch
        {
            "arrowup" => "↑",
            "arrowdown" => "↓",
            "arrowleft" => "←",
            "arrowright" => "→",
            "pageup" => isMac ? "Page Up" : "PgUp",
            "pagedown" => isMac ? "Page Down" : "PgDn",
            "space" => "Space",
            "enter" => isMac ? "↩" : "Enter",
            "escape" => "Esc",
            "backspace" => isMac ? "⌫" : "Backspace",
            "delete" => isMac ? "⌦" : "Del",
            "tab" => "Tab",
            "home" => "Home",
            "end" => "End",
            "contextmenu" => "Menu",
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
                _ => "",
            }).OrderBy(s => s switch { "⌃" => 0, "⌥" => 1, "⇧" => 2, _ => 3 }));
            return symbols + keyText;
        }

        var names = mods.Select(m => m switch
        {
            "mod" or "ctrl" => "Ctrl",
            "alt" => "Alt",
            "shift" => "Shift",
            _ => m,
        }).Distinct().OrderBy(n => n switch { "Ctrl" => 0, "Alt" => 1, "Shift" => 2, _ => 3 });
        return string.Join("+", names.Append(keyText));
    }
}
