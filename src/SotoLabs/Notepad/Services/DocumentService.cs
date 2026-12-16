using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>
/// Holds the open tabs, their order, the active tab and recently closed tabs. Pure state:
/// it never touches the browser, which keeps tab behavior unit-testable.
/// </summary>
public sealed class DocumentService
{
    public const int MaxClosedDocuments = 10;

    private readonly List<NotepadDocument> documents = [];
    private readonly List<DocumentSnapshot> closed = [];

    /// <summary>Raised whenever tabs, their order or their metadata change.</summary>
    public event Action? Changed;

    public IReadOnlyList<NotepadDocument> Documents => documents;

    /// <summary>Most recently closed first.</summary>
    public IReadOnlyList<DocumentSnapshot> ClosedDocuments => closed;

    public string? ActiveId { get; private set; }

    public NotepadDocument? Active => ActiveId is null ? null : Find(ActiveId);

    public IEnumerable<NotepadDocument> ModifiedDocuments => documents.Where(d => d.IsModified);

    public NotepadDocument? Find(string id) => documents.FirstOrDefault(d => d.Id == id);

    public int IndexOf(string id) => documents.FindIndex(d => d.Id == id);

    public NotepadDocument CreateUntitled(TextEncoding encoding, LineEnding lineEnding) => new()
    {
        Encoding = encoding,
        LineEnding = lineEnding,
    };

    /// <summary>Adds a tab after the active one (or at <paramref name="index"/>) and optionally activates it.</summary>
    public void Add(NotepadDocument document, bool activate = true, int? index = null)
    {
        if (Find(document.Id) is not null) throw new InvalidOperationException("Document already open.");

        var insertAt = index ?? (ActiveId is null ? documents.Count : IndexOf(ActiveId) + 1);
        documents.Insert(Math.Clamp(insertAt, 0, documents.Count), document);
        if (activate || ActiveId is null) ActiveId = document.Id;
        NotifyChanged();
    }

    public bool Activate(string id)
    {
        if (Find(id) is null || ActiveId == id) return false;
        ActiveId = id;
        NotifyChanged();
        return true;
    }

    /// <summary>Removes a tab. When it was active, the tab to its right (else left) becomes active.</summary>
    public void Remove(string id)
    {
        var index = IndexOf(id);
        if (index < 0) return;
        documents.RemoveAt(index);
        if (ActiveId == id)
        {
            ActiveId = documents.Count == 0 ? null : documents[Math.Min(index, documents.Count - 1)].Id;
        }

        NotifyChanged();
    }

    /// <summary>Moves a tab to a new position (drag and drop, keyboard reordering).</summary>
    public void Move(string id, int newIndex)
    {
        var index = IndexOf(id);
        if (index < 0) return;
        newIndex = Math.Clamp(newIndex, 0, documents.Count - 1);
        if (newIndex == index) return;
        var doc = documents[index];
        documents.RemoveAt(index);
        documents.Insert(newIndex, doc);
        NotifyChanged();
    }

    /// <summary>Moves <paramref name="id"/> next to <paramref name="targetId"/>.</summary>
    public void MoveRelative(string id, string targetId, bool after)
    {
        if (id == targetId) return;
        var doc = Find(id);
        if (doc is null || Find(targetId) is null) return;
        documents.Remove(doc);
        var targetIndex = IndexOf(targetId);
        documents.Insert(after ? targetIndex + 1 : targetIndex, doc);
        NotifyChanged();
    }

    /// <summary>Id of the next (or previous) tab, wrapping around.</summary>
    public string? Neighbor(int direction)
    {
        if (documents.Count == 0) return null;
        var index = ActiveId is null ? 0 : IndexOf(ActiveId);
        var next = ((index + direction) % documents.Count + documents.Count) % documents.Count;
        return documents[next].Id;
    }

    /// <summary>Remembers a closed tab. Returns ids of older entries evicted by the limit.</summary>
    public IReadOnlyList<string> PushClosed(DocumentSnapshot snapshot)
    {
        closed.RemoveAll(c => c.Id == snapshot.Id);
        closed.Insert(0, snapshot);
        var evicted = closed.Skip(MaxClosedDocuments).Select(c => c.Id).ToList();
        if (evicted.Count > 0) closed.RemoveRange(MaxClosedDocuments, evicted.Count);
        NotifyChanged();
        return evicted;
    }

    /// <summary>Removes and returns the most recently closed tab.</summary>
    public DocumentSnapshot? PopClosed()
    {
        if (closed.Count == 0) return null;
        var snapshot = closed[0];
        closed.RemoveAt(0);
        NotifyChanged();
        return snapshot;
    }

    public void ClearClosed()
    {
        closed.Clear();
        NotifyChanged();
    }

    /// <summary>Replaces all state, used when restoring a session.</summary>
    public void Load(IEnumerable<NotepadDocument> docs, string? activeId, IEnumerable<DocumentSnapshot> closedDocs)
    {
        documents.Clear();
        documents.AddRange(docs);
        closed.Clear();
        closed.AddRange(closedDocs.Take(MaxClosedDocuments));
        ActiveId = documents.Any(d => d.Id == activeId) ? activeId : documents.FirstOrDefault()?.Id;
        NotifyChanged();
    }

    public EditorSession ToSession() => new()
    {
        ActiveDocumentId = ActiveId,
        Documents = documents.Select(d => d.ToSnapshot()).ToList(),
        ClosedDocuments = closed.ToList(),
        SavedAt = DateTimeOffset.UtcNow,
    };

    public void NotifyChanged() => Changed?.Invoke();
}
