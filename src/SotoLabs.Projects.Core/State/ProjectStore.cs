using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.State;

public interface IClock
{
    /// <summary>Current time with the user's local offset.</summary>
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Runs after the user's change inside the same scope (automation rules).</summary>
public interface IScopeProcessor
{
    void Process(ChangeScope scope);
}

/// <summary>A batch of entity writes for the persistence layer.</summary>
public sealed record PersistBatch(
    IReadOnlyList<(EntityKind Kind, string Id, string Json)> Puts,
    IReadOnlyList<(EntityKind Kind, string Id)> Deletes,
    IReadOnlyList<ActivityEntry> Activity,
    bool SettingsChanged)
{
    public bool IsEmpty => Puts.Count == 0 && Deletes.Count == 0 && Activity.Count == 0 && !SettingsChanged;
}

/// <summary>
/// The single authoritative in-memory state of the Projects app. All changes go through
/// <see cref="Mutate"/>, which records undo information, runs automation, collects activity, marks
/// records dirty for incremental persistence and raises <see cref="Changed"/>.
/// </summary>
public sealed class ProjectStore
{
    private readonly Dictionary<string, Workspace> workspaces = [];
    private readonly Dictionary<string, Board> boards = [];
    private readonly Dictionary<string, BoardList> lists = [];
    private readonly Dictionary<string, TaskCard> cards = [];
    private readonly Dictionary<string, BoardTemplate> templates = [];
    private readonly Dictionary<string, List<ActivityEntry>> activityByBoard = [];
    // Last removed object per entity, so undoing a delete brings back the same object (see Restore).
    private readonly Dictionary<(EntityKind, string), WeakReference<IEntity>> removed = [];

    private readonly HashSet<(EntityKind, string)> dirty = [];
    private readonly List<ActivityEntry> pendingActivity = [];
    private bool settingsDirty;

    private readonly List<UndoStep> undo = [];
    private readonly List<UndoStep> redo = [];

    // Index caches, rebuilt lazily when their kind changes.
    private readonly Dictionary<EntityKind, long> kindRevision = [];
    private long listIndexRevision = -1, cardIndexRevision = -1, boardIndexRevision = -1;
    private Dictionary<string, List<BoardList>> listsByBoard = [];
    private Dictionary<string, List<TaskCard>> cardsByList = [];
    private Dictionary<string, List<TaskCard>> cardsByBoard = [];
    private Dictionary<string, List<Board>> boardsByWorkspace = [];

    public ProjectStore(IClock? clock = null)
    {
        Clock = clock ?? new SystemClock();
        foreach (var kind in Enum.GetValues<EntityKind>()) kindRevision[kind] = 0;
    }

    public IClock Clock { get; }
    public IScopeProcessor? Automation { get; set; }
    public AppSettings Settings { get; private set; } = new();

    /// <summary>Incremented on every change. Components compare it to decide whether to re-render.</summary>
    public long Revision { get; private set; }

    /// <summary>Raised after every committed change, undo, redo or load.</summary>
    public event Action? Changed;

    /// <summary>Raised when there are new dirty records to persist.</summary>
    public event Action? Dirtied;

    public IReadOnlyDictionary<string, Workspace> Workspaces => workspaces;
    public IReadOnlyDictionary<string, Board> Boards => boards;
    public IReadOnlyDictionary<string, BoardList> Lists => lists;
    public IReadOnlyDictionary<string, TaskCard> Cards => cards;
    public IReadOnlyDictionary<string, BoardTemplate> Templates => templates;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public string? UndoLabel => undo.Count > 0 ? undo[^1].Label : null;
    public string? RedoLabel => redo.Count > 0 ? redo[^1].Label : null;
    public bool HasPendingChanges => dirty.Count > 0 || pendingActivity.Count > 0 || settingsDirty;

    // ---------------------------------------------------------------- queries

    public Workspace? FindWorkspace(string? id) => id is not null && workspaces.TryGetValue(id, out var w) ? w : null;
    public Board? FindBoard(string? id) => id is not null && boards.TryGetValue(id, out var b) ? b : null;
    public BoardList? FindList(string? id) => id is not null && lists.TryGetValue(id, out var l) ? l : null;
    public TaskCard? FindCard(string? id) => id is not null && cards.TryGetValue(id, out var c) ? c : null;
    public BoardTemplate? FindTemplate(string? id) => id is not null && templates.TryGetValue(id, out var t) ? t : null;

    /// <summary>Workspaces in display order (archived included; filter with <c>IsArchived</c>).</summary>
    public IReadOnlyList<Workspace> OrderedWorkspaces() =>
        workspaces.Values.OrderBy(w => w.Position).ThenBy(w => w.CreatedAt).ToList();

    public IReadOnlyList<Board> BoardsIn(string workspaceId)
    {
        EnsureBoardIndex();
        return boardsByWorkspace.TryGetValue(workspaceId, out var list) ? list : [];
    }

    /// <summary>All lists of a board in display order, archived included.</summary>
    public IReadOnlyList<BoardList> ListsOf(string boardId)
    {
        EnsureListIndex();
        return listsByBoard.TryGetValue(boardId, out var list) ? list : [];
    }

    public IReadOnlyList<BoardList> ActiveListsOf(string boardId) => ListsOf(boardId).Where(l => !l.IsArchived).ToList();

    /// <summary>All cards in a list in display order, archived included.</summary>
    public IReadOnlyList<TaskCard> CardsIn(string listId)
    {
        EnsureCardIndex();
        return cardsByList.TryGetValue(listId, out var list) ? list : [];
    }

    public IReadOnlyList<TaskCard> ActiveCardsIn(string listId) => CardsIn(listId).Where(c => !c.IsArchived).ToList();

    /// <summary>All cards of a board (any list, archived included).</summary>
    public IReadOnlyList<TaskCard> CardsOf(string boardId)
    {
        EnsureCardIndex();
        return cardsByBoard.TryGetValue(boardId, out var list) ? list : [];
    }

    /// <summary>Non-archived cards on non-archived lists of a board, in board order (list, then position).</summary>
    public IReadOnlyList<TaskCard> VisibleCardsOf(string boardId)
    {
        var result = new List<TaskCard>();
        foreach (var list in ListsOf(boardId))
        {
            if (list.IsArchived) continue;
            foreach (var card in CardsIn(list.Id))
            {
                if (!card.IsArchived) result.Add(card);
            }
        }
        return result;
    }

    public IReadOnlyList<ActivityEntry> ActivityOf(string boardId) =>
        activityByBoard.TryGetValue(boardId, out var list) ? list : [];

    public IEnumerable<ActivityEntry> ActivityOfCard(TaskCard card) =>
        ActivityOf(card.BoardId).Where(a => a.CardId == card.Id);

    public long RevisionOf(EntityKind kind) => kindRevision[kind];

    /// <summary>Marks the cached indexes of a kind as stale (called whenever an entity is about to change).</summary>
    internal void Invalidate(EntityKind kind) => kindRevision[kind]++;

    private void EnsureBoardIndex()
    {
        if (boardIndexRevision == kindRevision[EntityKind.Board]) return;
        boardsByWorkspace = boards.Values
            .GroupBy(b => b.WorkspaceId)
            .ToDictionary(g => g.Key, g => g.OrderBy(b => b.Position).ThenBy(b => b.CreatedAt).ToList());
        boardIndexRevision = kindRevision[EntityKind.Board];
    }

    private void EnsureListIndex()
    {
        if (listIndexRevision == kindRevision[EntityKind.List]) return;
        listsByBoard = lists.Values
            .GroupBy(l => l.BoardId)
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.Position).ThenBy(l => l.CreatedAt).ToList());
        listIndexRevision = kindRevision[EntityKind.List];
    }

    private void EnsureCardIndex()
    {
        if (cardIndexRevision == kindRevision[EntityKind.Card]) return;
        cardsByList = new Dictionary<string, List<TaskCard>>();
        cardsByBoard = new Dictionary<string, List<TaskCard>>();
        foreach (var card in cards.Values)
        {
            if (!cardsByList.TryGetValue(card.ListId, out var inList)) cardsByList[card.ListId] = inList = [];
            inList.Add(card);
            if (!cardsByBoard.TryGetValue(card.BoardId, out var inBoard)) cardsByBoard[card.BoardId] = inBoard = [];
            inBoard.Add(card);
        }
        foreach (var list in cardsByList.Values) list.Sort(CompareCards);
        cardIndexRevision = kindRevision[EntityKind.Card];
    }

    private static int CompareCards(TaskCard a, TaskCard b)
    {
        var byPosition = a.Position.CompareTo(b.Position);
        return byPosition != 0 ? byPosition : a.CreatedAt.CompareTo(b.CreatedAt);
    }

    // ---------------------------------------------------------------- loading

    /// <summary>Replaces all state (initial load, reload from another tab, full restore). Clears undo history.</summary>
    public void Load(StoreSnapshot snapshot)
    {
        workspaces.Clear();
        boards.Clear();
        lists.Clear();
        cards.Clear();
        templates.Clear();
        activityByBoard.Clear();
        removed.Clear();
        foreach (var w in snapshot.Workspaces) workspaces[w.Id] = w;
        foreach (var b in snapshot.Boards) boards[b.Id] = b;
        foreach (var l in snapshot.Lists) lists[l.Id] = l;
        foreach (var c in snapshot.Cards) cards[c.Id] = c;
        foreach (var t in snapshot.Templates) templates[t.Id] = t;
        foreach (var a in snapshot.Activity.OrderBy(a => a.Timestamp)) AppendActivity(a);
        Settings = snapshot.Settings ?? new AppSettings();
        undo.Clear();
        redo.Clear();
        foreach (var kind in Enum.GetValues<EntityKind>()) kindRevision[kind]++;
        Revision++;
        Changed?.Invoke();
    }

    /// <summary>
    /// Replaces all data with <paramref name="snapshot"/> and marks everything for saving: records that
    /// are not in the snapshot are deleted from storage. Used by "restore backup (replace)". Not undoable.
    /// </summary>
    public void ReplaceAll(StoreSnapshot snapshot)
    {
        var old = new List<(EntityKind, string)>();
        old.AddRange(workspaces.Keys.Select(id => (EntityKind.Workspace, id)));
        old.AddRange(boards.Keys.Select(id => (EntityKind.Board, id)));
        old.AddRange(lists.Keys.Select(id => (EntityKind.List, id)));
        old.AddRange(cards.Keys.Select(id => (EntityKind.Card, id)));
        old.AddRange(templates.Keys.Select(id => (EntityKind.Template, id)));
        ReplacedAll = true;
        Load(snapshot);
        foreach (var key in old) dirty.Add(key);
        foreach (var w in snapshot.Workspaces) dirty.Add((EntityKind.Workspace, w.Id));
        foreach (var b in snapshot.Boards) dirty.Add((EntityKind.Board, b.Id));
        foreach (var l in snapshot.Lists) dirty.Add((EntityKind.List, l.Id));
        foreach (var c in snapshot.Cards) dirty.Add((EntityKind.Card, c.Id));
        foreach (var t in snapshot.Templates) dirty.Add((EntityKind.Template, t.Id));
        pendingActivity.Clear();
        pendingActivity.AddRange(snapshot.Activity);
        settingsDirty = true;
        Dirtied?.Invoke();
    }

    /// <summary>
    /// Set by <see cref="ReplaceAll"/>; the persistence layer clears the activity store before writing the
    /// next batch and then resets this flag.
    /// </summary>
    public bool ReplacedAll { get; set; }

    /// <summary>Everything in the store as a snapshot (for backups). Entities are shared, not cloned.</summary>
    public StoreSnapshot ToSnapshot() => new()
    {
        Workspaces = workspaces.Values.ToList(),
        Boards = boards.Values.ToList(),
        Lists = lists.Values.ToList(),
        Cards = cards.Values.ToList(),
        Templates = templates.Values.ToList(),
        Activity = activityByBoard.Values.SelectMany(a => a).ToList(),
        Settings = Settings,
    };

    private void AppendActivity(ActivityEntry entry)
    {
        if (!activityByBoard.TryGetValue(entry.BoardId, out var list)) activityByBoard[entry.BoardId] = list = [];
        list.Add(entry);
    }

    // ---------------------------------------------------------------- mutation

    /// <summary>Applies one user operation. Everything changed inside <paramref name="action"/> becomes one undo step.</summary>
    public void Mutate(string label, Action<ChangeScope> action, bool undoable = true)
        => Mutate<object?>(label, scope => { action(scope); return null; }, undoable);

    public T Mutate<T>(string label, Func<ChangeScope, T> action, bool undoable = true)
    {
        var scope = new ChangeScope(this, Clock.Now);
        T result;
        try
        {
            result = action(scope);
            Automation?.Process(scope);
        }
        catch
        {
            Rollback(scope);
            throw;
        }
        Commit(label, scope, undoable);
        return result;
    }

    public void UpdateSettings(Action<AppSettings> change)
    {
        change(Settings);
        settingsDirty = true;
        Revision++;
        Dirtied?.Invoke();
        Changed?.Invoke();
    }

    private void Rollback(ChangeScope scope)
    {
        foreach (var (kind, id) in scope.Keys.Reverse())
        {
            Restore(kind, id, scope.BeforeOf(kind, id));
        }
    }

    private void Commit(string label, ChangeScope scope, bool undoable)
    {
        var changes = new List<EntityChange>();
        foreach (var (kind, id) in scope.Keys)
        {
            var before = scope.BeforeOf(kind, id);
            var current = Find(kind, id);
            string? after = null;
            if (current is not null)
            {
                after = ProjectJson.Serialize(current);
                if (after == before) continue;
                if (before is not null)
                {
                    current.UpdatedAt = scope.Now;
                    after = ProjectJson.Serialize(current);
                }
            }
            else if (before is null)
            {
                continue; // added then removed in the same scope
            }
            changes.Add(new EntityChange(kind, id, before, after));
            dirty.Add((kind, id));
            kindRevision[kind]++;
        }

        foreach (var entry in scope.Activity)
        {
            AppendActivity(entry);
            pendingActivity.Add(entry);
        }

        var droppedActivity = false;
        foreach (var boardId in scope.DroppedBoards)
        {
            if (FindBoard(boardId) is null) droppedActivity |= DropActivity(boardId).Count > 0;
        }

        if (changes.Count == 0 && scope.Activity.Count == 0 && !droppedActivity) return;

        if (undoable && changes.Count > 0)
        {
            undo.Add(new UndoStep(label, changes));
            if (undo.Count > Math.Max(1, Settings.UndoDepth)) undo.RemoveAt(0);
            redo.Clear();
        }

        Revision++;
        Dirtied?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>Why the last Undo or Redo was refused, or null.</summary>
    public string? HistoryBlockedReason { get; private set; }

    public bool Undo()
    {
        HistoryBlockedReason = null;
        if (undo.Count == 0) return false;
        var step = undo[^1];
        if (WouldOrphan(step.Changes, useAfter: false))
        {
            HistoryBlockedReason = $"Can't undo “{step.Label}”: something added later depends on it.";
            return false;
        }
        undo.RemoveAt(undo.Count - 1);
        for (var i = step.Changes.Count - 1; i >= 0; i--)
        {
            var c = step.Changes[i];
            Restore(c.Kind, c.Id, c.Before);
            dirty.Add((c.Kind, c.Id));
        }
        redo.Add(step);
        Revision++;
        Dirtied?.Invoke();
        Changed?.Invoke();
        return true;
    }

    public bool Redo()
    {
        HistoryBlockedReason = null;
        if (redo.Count == 0) return false;
        var step = redo[^1];
        if (WouldOrphan(step.Changes, useAfter: true))
        {
            HistoryBlockedReason = $"Can't redo “{step.Label}”: something added later depends on it.";
            return false;
        }
        redo.RemoveAt(redo.Count - 1);
        foreach (var c in step.Changes)
        {
            Restore(c.Kind, c.Id, c.After);
            dirty.Add((c.Kind, c.Id));
        }
        undo.Add(step);
        Revision++;
        Dirtied?.Invoke();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// True when applying a step would delete a workspace, board or list that something outside the step still
    /// belongs to. Steps assume nothing else changed in between, but automation and recurring cards can add
    /// records without an undo step of their own (for example a recurring copy in a list the step created).
    /// </summary>
    private bool WouldOrphan(List<EntityChange> changes, bool useAfter)
    {
        var inStep = changes.Select(c => (c.Kind, c.Id)).ToHashSet();
        foreach (var c in changes)
        {
            if ((useAfter ? c.After : c.Before) is not null || Find(c.Kind, c.Id) is null) continue;
            var orphaned = c.Kind switch
            {
                EntityKind.Workspace => Boards.Values.Any(b => b.WorkspaceId == c.Id && !inStep.Contains((EntityKind.Board, b.Id))),
                EntityKind.Board => Lists.Values.Any(l => l.BoardId == c.Id && !inStep.Contains((EntityKind.List, l.Id)))
                                    || Cards.Values.Any(x => x.BoardId == c.Id && !inStep.Contains((EntityKind.Card, x.Id))),
                EntityKind.List => Cards.Values.Any(x => x.ListId == c.Id && !inStep.Contains((EntityKind.Card, x.Id))),
                _ => false,
            };
            if (orphaned) return true;
        }
        return false;
    }

    public void ClearHistory()
    {
        undo.Clear();
        redo.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// Puts an entity back to a recorded state. The existing object (or the last removed one) is updated in
    /// place, so references held by the UI or by callers stay attached to the store after undo and redo.
    /// </summary>
    private void Restore(EntityKind kind, string id, string? json)
    {
        if (json is null)
        {
            Delete(kind, id);
            return;
        }
        var restored = ProjectJson.Deserialize(kind, json);
        var existing = Find(kind, id);
        if (existing is null && removed.TryGetValue((kind, id), out var weak) && weak.TryGetTarget(out var old)) existing = old;
        if (existing is not null && existing.GetType() == restored.GetType())
        {
            CopyInto(existing, restored);
            Put(existing);
        }
        else
        {
            Put(restored);
        }
    }

    private static void CopyInto(IEntity target, IEntity source)
    {
        switch (target, source)
        {
            case (Workspace t, Workspace s): Assign(t, s); break;
            case (Board t, Board s): Assign(t, s); break;
            case (BoardList t, BoardList s): Assign(t, s); break;
            case (TaskCard t, TaskCard s): Assign(t, s); break;
            case (BoardTemplate t, BoardTemplate s): Assign(t, s); break;
        }
    }

    private static void Assign<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(T target, T source)
    {
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property is { CanRead: true, CanWrite: true } && property.GetIndexParameters().Length == 0)
                property.SetValue(target, property.GetValue(source));
        }
    }

    internal IEntity? Find(EntityKind kind, string id) => kind switch
    {
        EntityKind.Workspace => FindWorkspace(id),
        EntityKind.Board => FindBoard(id),
        EntityKind.List => FindList(id),
        EntityKind.Card => FindCard(id),
        EntityKind.Template => FindTemplate(id),
        _ => null,
    };

    internal void Put(IEntity entity)
    {
        var kind = ProjectJson.KindOf(entity);
        switch (entity)
        {
            case Workspace w: workspaces[w.Id] = w; break;
            case Board b: boards[b.Id] = b; break;
            case BoardList l: lists[l.Id] = l; break;
            case TaskCard c: cards[c.Id] = c; break;
            case BoardTemplate t: templates[t.Id] = t; break;
        }
        kindRevision[kind]++;
    }

    internal void Delete(EntityKind kind, string id)
    {
        if (Find(kind, id) is { } gone) removed[(kind, id)] = new WeakReference<IEntity>(gone);
        _ = kind switch
        {
            EntityKind.Workspace => workspaces.Remove(id),
            EntityKind.Board => boards.Remove(id),
            EntityKind.List => lists.Remove(id),
            EntityKind.Card => cards.Remove(id),
            EntityKind.Template => templates.Remove(id),
            _ => false,
        };
        kindRevision[kind]++;
    }

    // ---------------------------------------------------------------- persistence hand-off

    /// <summary>Takes everything that needs saving. Call <see cref="ReturnBatch"/> if saving fails.</summary>
    public PersistBatch TakeDirty()
    {
        var puts = new List<(EntityKind, string, string)>();
        var deletes = new List<(EntityKind, string)>();
        foreach (var (kind, id) in dirty)
        {
            var entity = Find(kind, id);
            if (entity is null) deletes.Add((kind, id));
            else puts.Add((kind, id, ProjectJson.Serialize(entity)));
        }
        dirty.Clear();
        var activity = pendingActivity.ToList();
        pendingActivity.Clear();
        var settings = settingsDirty;
        settingsDirty = false;
        return new PersistBatch(puts, deletes, activity, settings);
    }

    /// <summary>Puts a failed batch back so it is retried with the next save.</summary>
    public void ReturnBatch(PersistBatch batch)
    {
        foreach (var (kind, id, _) in batch.Puts) dirty.Add((kind, id));
        foreach (var (kind, id) in batch.Deletes) dirty.Add((kind, id));
        pendingActivity.InsertRange(0, batch.Activity);
        settingsDirty |= batch.SettingsChanged;
    }

    /// <summary>Removes activity entries for the given board (used when a board is permanently deleted).</summary>
    internal IReadOnlyList<ActivityEntry> DropActivity(string boardId)
    {
        if (!activityByBoard.Remove(boardId, out var entries)) return [];
        pendingActivity.RemoveAll(a => a.BoardId == boardId);
        return entries;
    }

    private sealed record UndoStep(string Label, List<EntityChange> Changes);
}
