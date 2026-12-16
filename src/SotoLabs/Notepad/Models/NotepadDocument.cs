namespace SotoLabs.Notepad.Models;

/// <summary>
/// One open tab. The text itself lives in the browser editor (one textarea per document) so
/// that typing, native undo history, selection and scroll position survive tab switches
/// without copying the document through .NET on every keystroke.
/// </summary>
public sealed class NotepadDocument
{
    public const string UntitledName = "Untitled";

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>File name shown on the tab (no path: browsers never expose paths).</summary>
    public string Name { get; set; } = UntitledName;

    /// <summary>True until the document is saved or was opened from a file.</summary>
    public bool IsUntitled { get; set; } = true;

    /// <summary>The user renamed this untitled tab, so its name no longer follows the text.</summary>
    public bool HasCustomName { get; set; }

    /// <summary>
    /// Temporary name taken from the first words of the text (see <c>DocumentTitle</c>), or null.
    /// Used only while the document is untitled and not renamed.
    /// </summary>
    public string? ContentTitle { get; set; }

    /// <summary>True while the tab is named after its text rather than a file or a chosen name.</summary>
    public bool UsesContentTitle => IsUntitled && !HasCustomName && !string.IsNullOrEmpty(ContentTitle);

    /// <summary>The name shown to the user: the file name, a chosen name, or the first words of the text.</summary>
    public string DisplayName => UsesContentTitle ? ContentTitle! : Name;

    /// <summary>True when the browser holds a writable file handle (File System Access API).</summary>
    public bool HasFileHandle { get; set; }

    /// <summary>True when the original bytes can be read again (for "Reopen with encoding").</summary>
    public bool HasSource { get; set; }

    /// <summary>Text differs from the last saved/opened text (tracked by the editor).</summary>
    public bool TextModified { get; set; }

    /// <summary>Encoding or line ending was changed since the last save.</summary>
    public bool FormatModified { get; set; }

    public bool IsModified => TextModified || FormatModified;

    public TextEncoding Encoding { get; set; } = TextEncoding.Utf8;

    /// <summary>Set for UTF-16 files that were opened without a byte order mark, so saving keeps them BOM-less.</summary>
    public bool OmitBom { get; set; }

    public LineEnding LineEnding { get; set; } = LineEnding.CrLf;

    /// <summary>The file mixed CRLF/LF/CR. Saving converts to <see cref="LineEnding"/> only after confirmation.</summary>
    public bool HasMixedLineEndings { get; set; }

    /// <summary>Original decoded text (with its original line breaks) of a file with mixed line endings.</summary>
    public string? OriginalMixedText { get; set; }

    /// <summary>Some bytes could not be decoded and were replaced with U+FFFD.</summary>
    public bool HasDecodingErrors { get; set; }

    /// <summary>Last-modified time (ms since epoch) of the file on disk when last read or written.</summary>
    public long? FileLastModified { get; set; }

    /// <summary>Last-modified value for which the user already answered an external-change prompt.</summary>
    public long? DismissedExternalChange { get; set; }

    /// <summary>Name suggested by Save As. A name taken from the text always gets ".txt".</summary>
    public string SuggestedFileName => UsesContentTitle
        ? ContentTitle + ".txt"
        : Name.Contains('.') ? Name : Name + ".txt";

    public DocumentSnapshot ToSnapshot() => new()
    {
        Id = Id,
        Name = Name,
        IsUntitled = IsUntitled,
        HasCustomName = HasCustomName,
        ContentTitle = ContentTitle,
        HasFileHandle = HasFileHandle,
        TextModified = TextModified,
        FormatModified = FormatModified,
        Encoding = Encoding,
        OmitBom = OmitBom,
        LineEnding = LineEnding,
        HasMixedLineEndings = HasMixedLineEndings,
        HasDecodingErrors = HasDecodingErrors,
        FileLastModified = FileLastModified,
    };

    public static NotepadDocument FromSnapshot(DocumentSnapshot s) => new()
    {
        Id = s.Id,
        Name = string.IsNullOrWhiteSpace(s.Name) ? UntitledName : s.Name,
        IsUntitled = s.IsUntitled,
        HasCustomName = s.HasCustomName,
        ContentTitle = string.IsNullOrWhiteSpace(s.ContentTitle) ? null : s.ContentTitle,
        HasFileHandle = s.HasFileHandle,
        TextModified = s.TextModified,
        FormatModified = s.FormatModified,
        Encoding = Enum.IsDefined(s.Encoding) ? s.Encoding : TextEncoding.Utf8,
        OmitBom = s.OmitBom,
        LineEnding = Enum.IsDefined(s.LineEnding) ? s.LineEnding : LineEnding.CrLf,
        HasMixedLineEndings = s.HasMixedLineEndings,
        HasDecodingErrors = s.HasDecodingErrors,
        FileLastModified = s.FileLastModified,
    };
}
