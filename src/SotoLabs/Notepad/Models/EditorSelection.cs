namespace SotoLabs.Notepad.Models;

/// <summary>
/// Snapshot of the active editor reported by the browser: caret, selection and size.
/// Offsets are UTF-16 code unit indexes into the editor's normalized (LF) text.
/// </summary>
public sealed record EditorState
{
    public string DocumentId { get; init; } = "";
    public int SelectionStart { get; init; }
    public int SelectionEnd { get; init; }

    /// <summary>1-based logical line of the caret.</summary>
    public int Line { get; init; } = 1;

    /// <summary>1-based column of the caret.</summary>
    public int Column { get; init; } = 1;

    /// <summary>Total number of characters in the document.</summary>
    public int Length { get; init; }

    /// <summary>Increments whenever the document text changes.</summary>
    public int Version { get; init; }

    /// <summary>Whether the document's undo history has an edit to undo.</summary>
    public bool CanUndo { get; init; }

    /// <summary>Whether an undone edit can be redone.</summary>
    public bool CanRedo { get; init; }

    public int SelectedLength => Math.Abs(SelectionEnd - SelectionStart);

    public static EditorState Empty { get; } = new();
}
