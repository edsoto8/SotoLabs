using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using Ctx = SotoLabs.Explorer.Models.CommandContext;

namespace SotoLabs.Tests.Explorer.Core;

public class KeyboardShortcutServiceTests
{
    private readonly KeyboardShortcutService service = new();

    // ---- Normalize ------------------------------------------------------------------------

    [Theory]
    [InlineData("a", "a")]
    [InlineData("A", "a")]
    [InlineData("Ctrl+Shift+F", "ctrl+shift+f")]
    [InlineData("shift+mod+f", "mod+shift+f")]
    [InlineData("shift+alt+ctrl+mod+x", "mod+ctrl+alt+shift+x")]
    [InlineData("Cmd+K", "mod+k")]
    [InlineData("meta+k", "mod+k")]
    [InlineData("command+k", "mod+k")]
    [InlineData("control+x", "ctrl+x")]
    [InlineData("option+x", "alt+x")]
    [InlineData("opt+x", "alt+x")]
    [InlineData("ctrl+ctrl+x", "ctrl+x")]
    [InlineData("  mod+k  ", "mod+k")]
    [InlineData("esc", "escape")]
    [InlineData("del", "delete")]
    [InlineData("up", "arrowup")]
    [InlineData("down", "arrowdown")]
    [InlineData("left", "arrowleft")]
    [InlineData("alt+right", "alt+arrowright")]
    [InlineData("return", "enter")]
    [InlineData("pgup", "pageup")]
    [InlineData("pgdn", "pagedown")]
    [InlineData("spacebar", "space")]
    [InlineData("F5", "f5")]
    [InlineData("shift+f6", "shift+f6")]
    public void Normalize_produces_the_canonical_form(string input, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Normalize(input));

    [Theory]
    [InlineData("shift+?", "?")]
    [InlineData("shift+/", "/")]
    [InlineData("mod+shift+/", "mod+/")]
    [InlineData("shift+[", "[")]
    [InlineData("shift+ö", "ö")]
    [InlineData("shift+1", "shift+1")]
    [InlineData("shift+a", "shift+a")]
    [InlineData("shift+arrowdown", "shift+arrowdown")]
    public void Shift_is_dropped_for_symbols_only(string input, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Normalize(input));

    [Theory]
    [InlineData("+", "+")]
    [InlineData("++", "+")]
    [InlineData("mod++", "mod++")]
    [InlineData("Ctrl++", "ctrl++")]
    [InlineData("shift++", "+")]
    [InlineData("mod+shift++", "mod++")]
    [InlineData("alt+mod++", "mod+alt++")]
    [InlineData("g +", "g +")]
    public void The_plus_key_is_supported(string input, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Normalize(input));

    [Theory]
    [InlineData("g g", "g g")]
    [InlineData("  G   G ", "g g")]
    [InlineData("ctrl+x ctrl+s", "ctrl+x ctrl+s")]
    [InlineData("g shift+h", "g shift+h")]
    public void Sequences_are_normalized_step_by_step(string input, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("foo+x")]
    [InlineData("x+y")]
    [InlineData("hyper+x")]
    [InlineData("cmd")]
    [InlineData("meta")]
    [InlineData("control")]
    [InlineData("option")]
    [InlineData("mod+cmd")]
    [InlineData("shift")]
    [InlineData("ctrl")]
    [InlineData("alt")]
    [InlineData("mod")]
    [InlineData("mod+")]
    [InlineData("ctrl+shift")]
    [InlineData("g foo+x")]
    [InlineData("g mod+")]
    public void Malformed_combos_and_lone_modifiers_normalize_to_null(string? input) =>
        Assert.Null(KeyboardShortcutService.Normalize(input));

    [Theory]
    [InlineData("mod+shift+f")]
    [InlineData("mod++")]
    [InlineData("g g")]
    [InlineData("?")]
    [InlineData("alt+arrowup")]
    public void Normalize_is_idempotent(string combo)
    {
        var once = KeyboardShortcutService.Normalize(combo);
        Assert.Equal(once, KeyboardShortcutService.Normalize(once));
    }

    // ---- Format ---------------------------------------------------------------------------

    [Theory]
    [InlineData("mod+shift+f", "Ctrl+Shift+F")]
    [InlineData("shift+alt+x", "Alt+Shift+X")]
    [InlineData("mod+ctrl+a", "Ctrl+A")]
    [InlineData("mod+alt+shift+x", "Ctrl+Alt+Shift+X")]
    [InlineData("alt+arrowleft", "Alt+←")]
    [InlineData("arrowup", "↑")]
    [InlineData("arrowdown", "↓")]
    [InlineData("arrowright", "→")]
    [InlineData("pagedown", "PgDn")]
    [InlineData("pageup", "PgUp")]
    [InlineData("f5", "F5")]
    [InlineData("escape", "Esc")]
    [InlineData("space", "Space")]
    [InlineData("enter", "Enter")]
    [InlineData("backspace", "Backspace")]
    [InlineData("delete", "Del")]
    [InlineData("tab", "Tab")]
    [InlineData("home", "Home")]
    [InlineData("end", "End")]
    [InlineData("contextmenu", "Menu")]
    [InlineData("?", "?")]
    [InlineData("/", "/")]
    [InlineData("mod+[", "Ctrl+[")]
    [InlineData("g g", "G then G")]
    [InlineData("g shift+h", "G then Shift+H")]
    [InlineData("+", "+")]
    [InlineData("mod++", "Ctrl++")]
    [InlineData("alt++", "Alt++")]
    [InlineData("mod+shift++", "Ctrl+Shift++")]
    [InlineData("g +", "G then +")]
    [InlineData("++", "+")]
    [InlineData("", "")]
    public void Format_on_Windows(string combo, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Format(combo, isMac: false));

    [Theory]
    [InlineData("mod+shift+f", "⇧⌘F")]
    [InlineData("mod+ctrl+alt+shift+a", "⌃⌥⇧⌘A")]
    [InlineData("shift+mod+alt+ctrl+a", "⌃⌥⇧⌘A")]
    [InlineData("ctrl+k", "⌃K")]
    [InlineData("alt+arrowup", "⌥↑")]
    [InlineData("enter", "↩")]
    [InlineData("backspace", "⌫")]
    [InlineData("delete", "⌦")]
    [InlineData("pageup", "Page Up")]
    [InlineData("pagedown", "Page Down")]
    [InlineData("g g", "G then G")]
    [InlineData("+", "+")]
    [InlineData("mod++", "⌘+")]
    [InlineData("alt+mod++", "⌥⌘+")]
    [InlineData("g +", "G then +")]
    public void Format_on_Mac(string combo, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.Format(combo, isMac: true));

    [Theory]
    [InlineData("+")]
    [InlineData("++")]
    [InlineData("+++")]
    [InlineData("mod++")]
    [InlineData("mod+")]
    [InlineData("+mod")]
    [InlineData("a+")]
    [InlineData("g + +")]
    [InlineData("   ")]
    public void Format_never_throws_on_plus_edge_cases(string combo)
    {
        // Regression: FormatStep used to crash on a bare "+" step.
        _ = KeyboardShortcutService.Format(combo, isMac: false);
        _ = KeyboardShortcutService.Format(combo, isMac: true);
    }

    [Theory]
    [InlineData("Ctrl++")]
    [InlineData("shift++")]
    [InlineData("+")]
    [InlineData("mod+shift+=")]
    public void Normalized_plus_combos_round_trip_through_Format(string input)
    {
        var normalized = KeyboardShortcutService.Normalize(input)!;
        var windows = KeyboardShortcutService.Format(KeyboardShortcutService.ForPlatform(normalized, false)!, false);
        var mac = KeyboardShortcutService.Format(normalized, true);
        Assert.False(string.IsNullOrEmpty(windows));
        Assert.False(string.IsNullOrEmpty(mac));
    }

    // ---- ForPlatform / IsReserved / IsVimCombo ---------------------------------------------

    [Theory]
    [InlineData("ctrl+x", false, "mod+x")]
    [InlineData("ctrl+x", true, "ctrl+x")]
    [InlineData("mod+ctrl+x", false, "mod+x")]
    [InlineData("mod+ctrl+x", true, "mod+ctrl+x")]
    [InlineData("ctrl+shift+x", false, "mod+shift+x")]
    [InlineData("ctrl+alt+x", false, "mod+alt+x")]
    [InlineData("ctrl+x ctrl+s", false, "mod+x mod+s")]
    [InlineData("g g", false, "g g")]
    [InlineData("ctrl", false, "ctrl")]
    [InlineData("mod++", false, "mod++")]
    public void ForPlatform_merges_ctrl_into_mod_off_Mac(string combo, bool mac, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.ForPlatform(combo, mac));

    [Fact]
    public void ForPlatform_passes_null_through()
    {
        Assert.Null(KeyboardShortcutService.ForPlatform(null, false));
        Assert.Null(KeyboardShortcutService.ForPlatform(null, true));
    }

    [Theory]
    [InlineData("mod+t", false, true)]
    [InlineData("Ctrl+T", false, true)]
    [InlineData("ctrl+t", true, false)]
    [InlineData("cmd+t", true, true)]
    [InlineData("Cmd+Q", true, true)]
    [InlineData("alt+f4", false, true)]
    [InlineData("mod+shift+tab", false, true)]
    [InlineData("mod+9", false, true)]
    [InlineData("mod+space", true, true)]
    [InlineData("mod+space", false, false)]
    [InlineData("mod+shift+3", true, true)]
    [InlineData("mod+shift+3", false, false)]
    [InlineData("mod+k", false, false)]
    [InlineData("mod+k", true, false)]
    [InlineData("garbage+x", false, false)]
    [InlineData("", false, false)]
    public void IsReserved_knows_browser_and_macOS_shortcuts(string combo, bool mac, bool expected) =>
        Assert.Equal(expected, KeyboardShortcutService.IsReserved(combo, mac));

    [Theory]
    [InlineData("g g", true)]
    [InlineData("g h", true)]
    [InlineData("/", true)]
    [InlineData("j", true)]
    [InlineData("shift+g", true)]
    [InlineData("ö", true)]
    [InlineData("?", false)]
    [InlineData("1", false)]
    [InlineData("shift+1", false)]
    [InlineData("mod+a", false)]
    [InlineData("alt+a", false)]
    [InlineData("f5", false)]
    [InlineData("arrowdown", false)]
    [InlineData("space", false)]
    public void IsVimCombo_detects_bare_letters_slash_and_sequences(string combo, bool expected) =>
        Assert.Equal(expected, KeyboardShortcutService.IsVimCombo(combo));

    // ---- FromKeyEvent ---------------------------------------------------------------------

    // Expected values were produced by running comboOf() from wwwroot/js/explorer/keys.js with the
    // same KeyboardEvent fields, so the recorder in .NET and the matcher in the browser agree.
    [Theory]
    [InlineData("a", "KeyA", false, false, false, false, false, "a")]
    [InlineData("A", "KeyA", false, false, true, false, false, "shift+a")]
    [InlineData("?", "Slash", false, false, true, false, false, "?")]
    [InlineData("/", "Slash", false, false, false, false, false, "/")]
    [InlineData("k", "KeyK", true, false, false, false, false, "mod+k")]
    [InlineData("k", "KeyK", true, false, false, false, true, "ctrl+k")]
    [InlineData("k", "KeyK", false, false, false, true, true, "mod+k")]
    [InlineData("k", "KeyK", false, false, false, true, false, "k")]
    [InlineData("†", "KeyT", false, true, false, false, true, "alt+t")]
    [InlineData("ˇ", "KeyT", false, true, true, false, true, "alt+shift+t")]
    [InlineData(" ", "Space", false, false, false, false, false, "space")]
    [InlineData("Spacebar", "Space", false, false, false, false, false, "space")]
    [InlineData("Esc", "Escape", false, false, false, false, false, "escape")]
    [InlineData("Escape", "Escape", false, false, false, false, false, "escape")]
    [InlineData("ArrowDown", "ArrowDown", false, false, true, false, false, "shift+arrowdown")]
    [InlineData("+", "Equal", true, false, true, false, false, "mod++")]
    [InlineData("+", "NumpadAdd", true, false, false, false, false, "mod++")]
    [InlineData("F5", "F5", false, false, false, false, false, "f5")]
    [InlineData("&", "Digit1", true, false, false, false, false, "mod+1")]
    [InlineData("Ö", "Semicolon", false, false, true, false, false, "ö")]
    [InlineData("ö", "Semicolon", false, false, false, false, false, "ö")]
    [InlineData("@", "KeyQ", true, true, false, false, false, "mod+alt+q")]
    [InlineData("x", "KeyX", true, true, true, true, true, "mod+ctrl+alt+shift+x")]
    [InlineData("PageDown", "PageDown", true, false, false, false, false, "mod+pagedown")]
    [InlineData("Enter", "Enter", false, false, false, false, false, "enter")]
    [InlineData("1", "Digit1", false, false, true, false, false, "shift+1")]
    [InlineData("!", "Digit1", false, false, true, false, false, "!")]
    [InlineData("G", "KeyG", false, false, true, false, false, "shift+g")]
    [InlineData("Tab", "Tab", true, false, true, false, false, "mod+shift+tab")]
    [InlineData("[", "BracketLeft", true, false, false, false, false, "mod+[")]
    [InlineData("é", "Digit2", false, false, false, false, false, "é")]
    [InlineData("ß", "Minus", false, false, true, false, false, "ß")]
    [InlineData("Ω", "KeyZ", false, true, false, false, true, "alt+z")]
    [InlineData("F6", "F6", false, false, true, false, false, "shift+f6")]
    [InlineData("Delete", "Delete", false, false, false, false, false, "delete")]
    [InlineData("Home", "Home", false, true, false, false, false, "alt+home")]
    public void FromKeyEvent_matches_keys_js_comboOf(string key, string code, bool ctrl, bool alt, bool shift, bool meta, bool mac, string expected) =>
        Assert.Equal(expected, KeyboardShortcutService.FromKeyEvent(key, code, ctrl, alt, shift, meta, mac));

    [Theory]
    [InlineData("Shift")]
    [InlineData("Control")]
    [InlineData("Alt")]
    [InlineData("Meta")]
    [InlineData("AltGraph")]
    [InlineData("Dead")]
    [InlineData("Unidentified")]
    [InlineData("")]
    public void FromKeyEvent_ignores_lone_modifiers_and_unknown_keys(string key) =>
        Assert.Null(KeyboardShortcutService.FromKeyEvent(key, null, true, false, true, false, false));

    [Fact]
    public void FromKeyEvent_tolerates_a_missing_code()
    {
        Assert.Equal("mod+k", KeyboardShortcutService.FromKeyEvent("k", null, true, false, false, false, false));
        Assert.Equal("alt+†", KeyboardShortcutService.FromKeyEvent("†", null, false, true, false, false, true));
    }

    [Fact]
    public void Recorded_combos_are_already_normalized()
    {
        foreach (var (key, code) in new[] { ("a", "KeyA"), ("?", "Slash"), ("+", "Equal"), ("ArrowUp", "ArrowUp"), ("F2", "F2") })
        {
            var combo = KeyboardShortcutService.FromKeyEvent(key, code, true, false, true, false, false)!;
            Assert.Equal(combo, KeyboardShortcutService.Normalize(combo));
        }
    }

    // ---- BuildBindings --------------------------------------------------------------------

    private static ExplorerCommand Cmd(string id, string[] keys, string[]? mac = null, string context = Ctx.Global, bool vim = false,
        bool inputs = false, bool focus = false) =>
        new()
        {
            Id = id, Title = id, Keys = keys, MacKeys = mac, Context = context, Vim = vim, AllowInInputs = inputs, FocusesInput = focus,
            Execute = _ => Task.CompletedTask,
        };

    private static readonly ExplorerCommand[] Commands =
    [
        Cmd("nav.back", ["alt+arrowleft", "mod+["]),
        Cmd("list.down", ["arrowdown", "j"], context: Ctx.List),
        Cmd("list.top", ["home", "g g"], context: Ctx.List),
        Cmd("search.focus", ["/", "mod+f"], inputs: true, focus: true),
        Cmd("vim.left", ["h"], context: Ctx.List, vim: true),
        Cmd("copy", ["ctrl+c"]),
        Cmd("palette", ["mod+shift+p"], mac: ["mod+shift+p", "f1"], inputs: true),
        Cmd("broken", ["foo+bar", "", "mod+"]),
    ];

    private static readonly Dictionary<string, List<string>> NoOverrides = [];

    private IReadOnlyList<KeyBinding> Build(IReadOnlyDictionary<string, List<string>>? overrides = null, bool mac = false, bool vim = false) =>
        service.BuildBindings(Commands, overrides ?? NoOverrides, mac, vim);

    private static string[] CombosOf(IEnumerable<KeyBinding> bindings, string command) =>
        bindings.Where(b => b.Command == command).Select(b => b.Combo).ToArray();

    [Fact]
    public void Without_Vim_mode_vim_style_defaults_are_not_bound()
    {
        var b = Build();
        Assert.Equal(["arrowdown"], CombosOf(b, "list.down"));
        Assert.Equal(["home"], CombosOf(b, "list.top"));
        Assert.Equal(["mod+f"], CombosOf(b, "search.focus"));
        Assert.Empty(CombosOf(b, "vim.left"));
        Assert.DoesNotContain(b, x => KeyboardShortcutService.IsVimCombo(x.Combo));
    }

    [Fact]
    public void Vim_mode_binds_letters_sequences_slash_and_vim_commands()
    {
        var b = Build(vim: true);
        Assert.Equal(["arrowdown", "j"], CombosOf(b, "list.down"));
        Assert.Equal(["home", "g g"], CombosOf(b, "list.top"));
        Assert.Equal(["/", "mod+f"], CombosOf(b, "search.focus"));
        Assert.Equal(["h"], CombosOf(b, "vim.left"));
    }

    [Fact]
    public void User_overrides_replace_defaults_and_apply_even_without_Vim_mode()
    {
        var overrides = new Dictionary<string, List<string>>
        {
            ["list.down"] = ["k"],
            ["nav.back"] = [],
            ["copy"] = ["Ctrl+Shift+C", "nonsense+x"],
        };
        var b = Build(overrides);
        Assert.Equal(["k"], CombosOf(b, "list.down"));
        Assert.Empty(CombosOf(b, "nav.back"));
        Assert.Equal(["mod+shift+c"], CombosOf(b, "copy"));
    }

    [Fact]
    public void Overriding_a_vim_only_command_does_not_bind_it_outside_Vim_mode()
    {
        var overrides = new Dictionary<string, List<string>> { ["vim.left"] = ["alt+h"] };
        Assert.Empty(CombosOf(Build(overrides), "vim.left"));
        Assert.Equal(["alt+h"], CombosOf(Build(overrides, vim: true), "vim.left"));
    }

    [Fact]
    public void Bindings_are_normalized_for_the_platform()
    {
        var windows = Build();
        Assert.Equal(["mod+c"], CombosOf(windows, "copy"));
        Assert.Equal(["alt+arrowleft", "mod+["], CombosOf(windows, "nav.back"));
        Assert.Equal(["mod+shift+p"], CombosOf(windows, "palette"));

        var mac = Build(mac: true);
        Assert.Equal(["ctrl+c"], CombosOf(mac, "copy"));
        Assert.Equal(["mod+shift+p", "f1"], CombosOf(mac, "palette"));
    }

    [Fact]
    public void Malformed_keys_are_skipped()
    {
        Assert.Empty(CombosOf(Build(), "broken"));
        Assert.Empty(CombosOf(Build(vim: true), "broken"));
    }

    [Fact]
    public void Bindings_carry_context_and_input_flags()
    {
        var b = Build();
        Assert.All(b.Where(x => x.Command == "list.down"), x => Assert.Equal(Ctx.List, x.Context));
        Assert.All(b.Where(x => x.Command == "search.focus"), x => Assert.True(x.AllowInInputs));
        Assert.All(b.Where(x => x.Command == "nav.back"), x => Assert.False(x.AllowInInputs));
    }

    [Fact]
    public void Bindings_carry_whether_the_command_moves_focus_into_a_text_field()
    {
        var b = Build();
        Assert.Contains(b, x => x.Command == "search.focus");
        Assert.All(b.Where(x => x.Command == "search.focus"), x => Assert.True(x.FocusesInput));
        Assert.All(b.Where(x => x.Command != "search.focus"), x => Assert.False(x.FocusesInput));
    }

    [Fact]
    public void KeysFor_prefers_overrides_then_platform_defaults()
    {
        var palette = Commands.Single(c => c.Id == "palette");
        Assert.Equal(["mod+shift+p"], KeyboardShortcutService.KeysFor(palette, NoOverrides, isMac: false));
        Assert.Equal(["mod+shift+p", "f1"], KeyboardShortcutService.KeysFor(palette, NoOverrides, isMac: true));
        var overrides = new Dictionary<string, List<string>> { ["palette"] = ["f2"] };
        Assert.Equal(["f2"], KeyboardShortcutService.KeysFor(palette, overrides, isMac: true));
    }

    // ---- conflicts ------------------------------------------------------------------------

    [Fact]
    public void FindConflicts_reports_same_combo_in_the_same_context_only()
    {
        var bindings = new[]
        {
            new KeyBinding("mod+k", "a", Ctx.Global, false),
            new KeyBinding("mod+k", "b", Ctx.Global, false),
            new KeyBinding("mod+k", "c", Ctx.List, false),
            new KeyBinding("f2", "d", Ctx.List, false),
            new KeyBinding("f2", "d", Ctx.List, false),
            new KeyBinding("enter", "e", Ctx.List, false),
            new KeyBinding("enter", "f", Ctx.Sidebar, false),
        };
        var conflict = Assert.Single(service.FindConflicts(bindings));
        Assert.Equal("mod+k", conflict.Combo);
        Assert.Equal(Ctx.Global, conflict.Context);
        Assert.Equal(["a", "b"], conflict.Commands);
    }

    [Fact]
    public void Default_bindings_without_Vim_have_no_conflicts_in_the_test_set()
    {
        Assert.Empty(service.FindConflicts(Build()));
        var overrides = new Dictionary<string, List<string>> { ["copy"] = ["alt+arrowleft"] };
        var conflict = Assert.Single(service.FindConflicts(Build(overrides)));
        Assert.Equal(["nav.back", "copy"], conflict.Commands);
    }

    [Fact]
    public void ConflictsWith_considers_overlapping_contexts_and_excludes_the_command_itself()
    {
        var bindings = new[]
        {
            new KeyBinding("mod+k", "global.cmd", Ctx.Global, false),
            new KeyBinding("enter", "list.open", Ctx.List, false),
            new KeyBinding("enter", "sidebar.open", Ctx.Sidebar, false),
        };
        Assert.Equal(["global.cmd"], service.ConflictsWith(bindings, "Mod+K", Ctx.List, "new.cmd"));
        Assert.Empty(service.ConflictsWith(bindings, "mod+k", Ctx.Global, "global.cmd"));
        Assert.Equal(["list.open"], service.ConflictsWith(bindings, "enter", Ctx.List, "x"));
        Assert.Equal(["list.open", "sidebar.open"], service.ConflictsWith(bindings, "enter", Ctx.Global, "x"));
        Assert.Empty(service.ConflictsWith(bindings, "enter", Ctx.Preview, "x"));
        Assert.Empty(service.ConflictsWith(bindings, "not+a+combo", Ctx.Global, "x"));
    }
}
