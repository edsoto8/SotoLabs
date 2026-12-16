namespace SotoLabs.Notepad.Models;

/// <summary>
/// Metadata persisted for session recovery. Document text, caret and scroll positions are
/// written separately by the browser editor so large documents never round-trip through .NET.
/// </summary>
public sealed class EditorSession
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string? ActiveDocumentId { get; set; }
    public List<DocumentSnapshot> Documents { get; set; } = [];
    public List<DocumentSnapshot> ClosedDocuments { get; set; } = [];
    public DateTimeOffset SavedAt { get; set; }
}

/// <summary>Everything about a tab except its text and view state.</summary>
public sealed class DocumentSnapshot
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsUntitled { get; set; }
    public bool HasCustomName { get; set; }
    public string? ContentTitle { get; set; }
    public bool HasFileHandle { get; set; }
    public bool TextModified { get; set; }
    public bool FormatModified { get; set; }
    public TextEncoding Encoding { get; set; }
    public bool OmitBom { get; set; }
    public LineEnding LineEnding { get; set; }
    public bool HasMixedLineEndings { get; set; }
    public bool HasDecodingErrors { get; set; }
    public long? FileLastModified { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}
