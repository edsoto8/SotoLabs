namespace SotoLabs.Notepad.Models;

/// <summary>Text encodings Notepad can read and write.</summary>
public enum TextEncoding
{
    Utf8,
    Utf8Bom,
    Utf16Le,
    Utf16Be,

    /// <summary>Windows-1252, shown as "ANSI" like Windows Notepad.</summary>
    Windows1252,
}

public static class TextEncodingExtensions
{
    public static IReadOnlyList<TextEncoding> All { get; } =
        [TextEncoding.Utf8, TextEncoding.Utf8Bom, TextEncoding.Utf16Le, TextEncoding.Utf16Be, TextEncoding.Windows1252];

    public static string DisplayName(this TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf8 => "UTF-8",
        TextEncoding.Utf8Bom => "UTF-8 with BOM",
        TextEncoding.Utf16Le => "UTF-16 LE",
        TextEncoding.Utf16Be => "UTF-16 BE",
        TextEncoding.Windows1252 => "ANSI",
        _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
    };

    /// <summary>Longer description used in menus and settings.</summary>
    public static string Description(this TextEncoding encoding) => encoding switch
    {
        TextEncoding.Windows1252 => "ANSI (Windows-1252)",
        _ => encoding.DisplayName(),
    };

    public static bool IsUtf16(this TextEncoding encoding) =>
        encoding is TextEncoding.Utf16Le or TextEncoding.Utf16Be;
}
