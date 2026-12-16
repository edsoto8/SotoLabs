using System.Reflection;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Tests.Services;

public class KeyboardShortcutsTests
{
    [Theory]
    [InlineData("mod+s", "Ctrl+S", "⌘S")]
    [InlineData("mod+shift+s", "Ctrl+Shift+S", "⇧⌘S")]
    [InlineData("mod+alt+s", "Ctrl+Alt+S", "⌥⌘S")]
    [InlineData("shift+mod+alt+s", "Ctrl+Alt+Shift+S", "⌥⇧⌘S")]
    [InlineData("ctrl+shift+x", "Ctrl+Shift+X", "⌃⇧X")]
    [InlineData("f3", "F3", "F3")]
    [InlineData("shift+f3", "Shift+F3", "⇧F3")]
    [InlineData("f10", "F10", "F10")]
    [InlineData("mod+plus", "Ctrl+Plus", "⌘+")]
    [InlineData("mod+minus", "Ctrl+Minus", "⌘−")]
    [InlineData("mod+=", "Ctrl+Plus", "⌘+")]
    [InlineData("mod+-", "Ctrl+Minus", "⌘−")]
    [InlineData("mod+0", "Ctrl+0", "⌘0")]
    [InlineData("del", "Del", "⌦")]
    [InlineData("mod+tab", "Ctrl+Tab", "⌘Tab")]
    [InlineData("mod+shift+tab", "Ctrl+Shift+Tab", "⇧⌘Tab")]
    [InlineData("alt+pagedown", "Alt+Page Down", "⌥Page Down")]
    [InlineData("alt+pageup", "Alt+Page Up", "⌥Page Up")]
    public void Format_windows_and_mac(string combo, string windows, string mac)
    {
        Assert.Equal(windows, KeyboardShortcuts.Format(combo, isMac: false));
        Assert.Equal(mac, KeyboardShortcuts.Format(combo, isMac: true));
    }

    [Theory]
    [InlineData(NotepadCommands.Save, "Ctrl+S", "⌘S")]
    [InlineData(NotepadCommands.SaveAs, "Ctrl+Shift+S", "⇧⌘S")]
    [InlineData(NotepadCommands.Undo, "Ctrl+Z", "⌘Z")]
    [InlineData(NotepadCommands.Delete, "Del", "⌦")]
    [InlineData(NotepadCommands.ZoomIn, "Ctrl+Plus", "⌘+")]
    [InlineData(NotepadCommands.ZoomOut, "Ctrl+Minus", "⌘−")]
    [InlineData(NotepadCommands.FindPrevious, "Shift+F3", "⇧F3")]
    [InlineData(NotepadCommands.ReopenClosedTab, "Ctrl+Shift+T", "⇧⌘T")]
    public void DisplayFor_known_commands(string command, string windows, string mac)
    {
        Assert.Equal(windows, KeyboardShortcuts.DisplayFor(command, isMac: false));
        Assert.Equal(mac, KeyboardShortcuts.DisplayFor(command, isMac: true));
    }

    [Theory]
    [InlineData(NotepadCommands.Settings)]
    [InlineData(NotepadCommands.WordWrap)]
    [InlineData("no-such-command")]
    public void DisplayFor_commands_without_shortcut_is_null(string command)
    {
        Assert.Null(KeyboardShortcuts.DisplayFor(command, false));
    }

    [Fact]
    public void All_has_no_duplicate_combos()
    {
        var duplicates = KeyboardShortcuts.All
            .GroupBy(s => s.Combo.ToLowerInvariant())
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.Empty(duplicates);
    }

    [Fact]
    public void All_combos_are_lowercase_and_well_formed()
    {
        foreach (var shortcut in KeyboardShortcuts.All)
        {
            Assert.Equal(shortcut.Combo.ToLowerInvariant(), shortcut.Combo);
            Assert.DoesNotContain(" ", shortcut.Combo);
            Assert.False(string.IsNullOrEmpty(shortcut.Combo));
        }
    }

    [Fact]
    public void All_commands_are_known_notepad_commands()
    {
        var known = typeof(NotepadCommands).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToHashSet();
        Assert.All(KeyboardShortcuts.All, s => Assert.Contains(s.Command, known));
    }

    [Fact]
    public void Native_editing_keys_are_left_to_the_textarea()
    {
        var combos = KeyboardShortcuts.All.Select(s => s.Combo).ToHashSet();
        foreach (var native in new[] { "mod+x", "mod+c", "mod+v", "mod+a", "del" })
        {
            Assert.DoesNotContain(native, combos);
        }
    }

    [Fact]
    public void Every_intercepted_command_except_focus_menu_has_a_menu_label()
    {
        foreach (var command in KeyboardShortcuts.All.Select(s => s.Command).Distinct().Where(c => c != NotepadCommands.FocusMenu))
        {
            Assert.NotNull(KeyboardShortcuts.DisplayFor(command, isMac: false));
            Assert.NotNull(KeyboardShortcuts.DisplayFor(command, isMac: true));
        }
    }
}
