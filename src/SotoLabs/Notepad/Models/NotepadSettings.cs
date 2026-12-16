namespace SotoLabs.Notepad.Models;

public enum ThemeMode { System, Light, Dark }

public enum FontStyleOption { Regular, Italic, Bold, BoldItalic }

public enum StartupBehavior { RestoreSession, NewDocument }

public enum OpenFilesIn { NewTab, NewWindow }

/// <summary>User preferences, persisted to localStorage.</summary>
public sealed class NotepadSettings
{
    public const int MinZoom = 25;
    public const int MaxZoom = 500;
    public const int MinFontSize = 6;
    public const int MaxFontSize = 72;

    public static IReadOnlyList<FontChoice> FontFamilies { get; } =
    [
        new("Consolas", "Consolas, 'Cascadia Mono', Menlo, monospace"),
        new("Cascadia Mono", "'Cascadia Mono', 'Cascadia Code', Consolas, monospace"),
        new("Courier New", "'Courier New', Courier, monospace"),
        new("Menlo", "Menlo, Monaco, Consolas, monospace"),
        new("Monaco", "Monaco, Menlo, Consolas, monospace"),
        new("Arial", "Arial, Helvetica, sans-serif"),
        new("Segoe UI", "'Segoe UI', system-ui, -apple-system, sans-serif"),
        new("System monospace", "ui-monospace, SFMono-Regular, 'SF Mono', Consolas, 'Liberation Mono', monospace"),
    ];

    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public string FontFamily { get; set; } = "Consolas";
    public FontStyleOption FontStyle { get; set; } = FontStyleOption.Regular;

    /// <summary>Font size in points, like Windows Notepad.</summary>
    public int FontSize { get; set; } = 11;

    public int ZoomPercent { get; set; } = 100;
    public bool WordWrap { get; set; } = true;
    public bool SpellCheck { get; set; } = true;
    public bool AutoCorrect { get; set; }
    public bool ShowStatusBar { get; set; } = true;
    public int TabWidth { get; set; } = 8;
    public TextEncoding DefaultEncoding { get; set; } = TextEncoding.Utf8;
    public LineEnding DefaultLineEnding { get; set; } = LineEnding.CrLf;
    public StartupBehavior Startup { get; set; } = StartupBehavior.RestoreSession;
    public OpenFilesIn OpenFilesIn { get; set; } = OpenFilesIn.NewTab;
    public bool SessionRecovery { get; set; } = true;

    /// <summary>Clamps out-of-range values, e.g. from hand-edited or older stored settings.</summary>
    public NotepadSettings Normalize()
    {
        ZoomPercent = Math.Clamp(ZoomPercent, MinZoom, MaxZoom);
        FontSize = Math.Clamp(FontSize, MinFontSize, MaxFontSize);
        TabWidth = Math.Clamp(TabWidth, 1, 16);
        if (!FontFamilies.Any(f => f.Name == FontFamily))
        {
            FontFamily = "Consolas";
        }

        if (!Enum.IsDefined(Theme)) Theme = ThemeMode.System;
        if (!Enum.IsDefined(FontStyle)) FontStyle = FontStyleOption.Regular;
        if (!Enum.IsDefined(DefaultEncoding)) DefaultEncoding = TextEncoding.Utf8;
        if (!Enum.IsDefined(DefaultLineEnding)) DefaultLineEnding = LineEnding.CrLf;
        if (!Enum.IsDefined(Startup)) Startup = StartupBehavior.RestoreSession;
        if (!Enum.IsDefined(OpenFilesIn)) OpenFilesIn = OpenFilesIn.NewTab;
        return this;
    }

    public NotepadSettings Clone() => (NotepadSettings)MemberwiseClone();

    public string FontCss => FontFamilies.FirstOrDefault(f => f.Name == FontFamily)?.Css ?? FontFamilies[0].Css;

    public string FontWeightCss => FontStyle is FontStyleOption.Bold or FontStyleOption.BoldItalic ? "700" : "400";

    public string FontStyleCss => FontStyle is FontStyleOption.Italic or FontStyleOption.BoldItalic ? "italic" : "normal";

    /// <summary>Effective editor font size in points after zoom.</summary>
    public double EffectiveFontSize => FontSize * ZoomPercent / 100.0;
}

public sealed record FontChoice(string Name, string Css);
