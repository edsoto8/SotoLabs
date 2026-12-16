namespace SotoLabs.Notepad.Models;

/// <summary>Line break sequence used when a document is written to bytes.</summary>
public enum LineEnding
{
    /// <summary>Windows: carriage return + line feed.</summary>
    CrLf,

    /// <summary>Unix, Linux and modern macOS: line feed.</summary>
    Lf,

    /// <summary>Classic Macintosh: carriage return.</summary>
    Cr,
}

public static class LineEndingExtensions
{
    public static string Sequence(this LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Lf => "\n",
        LineEnding.Cr => "\r",
        _ => throw new ArgumentOutOfRangeException(nameof(ending)),
    };

    /// <summary>Label shown in the status bar, matching Windows Notepad.</summary>
    public static string DisplayName(this LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "Windows (CRLF)",
        LineEnding.Lf => "Unix (LF)",
        LineEnding.Cr => "Macintosh (CR)",
        _ => throw new ArgumentOutOfRangeException(nameof(ending)),
    };

    public static string ShortName(this LineEnding ending) => ending switch
    {
        LineEnding.CrLf => "CRLF",
        LineEnding.Lf => "LF",
        LineEnding.Cr => "CR",
        _ => throw new ArgumentOutOfRangeException(nameof(ending)),
    };
}
