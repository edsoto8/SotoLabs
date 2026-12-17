using System.Reflection;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Pages;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Tests.Explorer.Components;

/// <summary>
/// The page's real command registry (titles, categories, default keys), registered without
/// rendering the page. Only registration runs; no command is executed or asked for availability.
/// </summary>
internal static class PageCommands
{
    public static IReadOnlyList<ExplorerCommand> Load()
    {
        var page = new ExplorerPage();
        var registry = new CommandRegistry();
        typeof(ExplorerPage).GetProperty("Commands", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, registry);
        typeof(ExplorerPage).GetMethod("RegisterCommands", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(page, null);
        return registry.All;
    }

    /// <summary>The page's DisplayKeys: shortcuts as shown in help, hiding Vim keys unless Vim mode (or a custom binding).</summary>
    public static IEnumerable<string> DisplayKeys(ExplorerCommand c, IReadOnlyDictionary<string, List<string>> overrides, bool isMac, bool vimMode)
    {
        var custom = overrides.ContainsKey(c.Id);
        foreach (var k in KeyboardShortcutService.KeysFor(c, overrides, isMac))
        {
            var n = KeyboardShortcutService.Normalize(k);
            if (n is null) continue;
            if (c.Vim && !vimMode) continue;
            if (!vimMode && !custom && KeyboardShortcutService.IsVimCombo(n)) continue;
            yield return KeyboardShortcutService.Format(KeyboardShortcutService.ForPlatform(n, isMac) ?? n, isMac);
        }
    }

    /// <summary>The page's VimKeys.</summary>
    public static IEnumerable<string> VimKeys(ExplorerCommand c, IReadOnlyDictionary<string, List<string>> overrides, bool isMac) =>
        KeyboardShortcutService.KeysFor(c, overrides, isMac).Select(KeyboardShortcutService.Normalize).OfType<string>()
            .Where(KeyboardShortcutService.IsVimCombo).Select(k => KeyboardShortcutService.Format(k, isMac));
}
