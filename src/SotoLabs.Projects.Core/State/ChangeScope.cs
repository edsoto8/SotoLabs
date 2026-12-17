using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.State;

/// <summary>One entity's state before and after a change, as JSON. Null means "did not exist".</summary>
public sealed record EntityChange(EntityKind Kind, string Id, string? Before, string? After);

/// <summary>Domain events raised inside a scope. Automation reacts to them.</summary>
public abstract record DomainEvent(string CardId);
public sealed record CardMovedEvent(string CardId, string FromListId, string ToListId) : DomainEvent(CardId);
public sealed record CardCompletionChangedEvent(string CardId, bool IsComplete) : DomainEvent(CardId);
public sealed record ChecklistCompletedEvent(string CardId) : DomainEvent(CardId);
public sealed record CardCreatedEvent(string CardId) : DomainEvent(CardId);

/// <summary>
/// Collects every change made by one user operation. Call <see cref="Touch"/> before modifying an
/// entity, <see cref="Add"/> for new entities and <see cref="Remove"/> for deletions. The store turns the
/// scope into one undo step, one persistence batch and one change notification.
/// </summary>
public sealed class ChangeScope
{
    private readonly ProjectStore store;
    private readonly Dictionary<(EntityKind, string), string?> before = [];
    private readonly List<(EntityKind Kind, string Id)> order = [];

    internal ChangeScope(ProjectStore store, DateTimeOffset now)
    {
        this.store = store;
        Now = now;
    }

    public DateTimeOffset Now { get; }
    public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
    public ProjectStore Store => store;
    internal List<DomainEvent> Events { get; } = [];
    internal List<ActivityEntry> Activity { get; } = [];

    /// <summary>Set by automation so its own changes are not logged as user edits twice.</summary>
    internal int AutomationDepth { get; set; }

    internal IEnumerable<(EntityKind Kind, string Id)> Keys => order;

    internal string? BeforeOf(EntityKind kind, string id) => before[(kind, id)];

    /// <summary>Records an entity's current state so the change can be undone. Call before modifying it.</summary>
    public T Touch<T>(T entity) where T : class, IEntity
    {
        var key = (ProjectJson.KindOf(entity), entity.Id);
        if (!before.ContainsKey(key))
        {
            before[key] = ProjectJson.Serialize(entity);
            order.Add(key);
        }
        // The caller is about to change the entity (possibly its list or position): drop cached indexes.
        store.Invalidate(key.Item1);
        return entity;
    }

    /// <summary>Adds a new entity to the store.</summary>
    public T Add<T>(T entity) where T : class, IEntity
    {
        var key = (ProjectJson.KindOf(entity), entity.Id);
        if (entity.CreatedAt == default) entity.CreatedAt = Now;
        entity.UpdatedAt = Now;
        if (!before.ContainsKey(key))
        {
            before[key] = null;
            order.Add(key);
        }
        store.Put(entity);
        return entity;
    }

    /// <summary>Permanently removes an entity from the store (undoable).</summary>
    public void Remove(IEntity entity)
    {
        Touch(entity);
        store.Delete(ProjectJson.KindOf(entity), entity.Id);
    }

    /// <summary>Boards whose activity history is dropped if they no longer exist when the scope commits.</summary>
    internal HashSet<string> DroppedBoards { get; } = [];

    public void Raise(DomainEvent domainEvent) => Events.Add(domainEvent);

    public void Log(string boardId, string? cardId, ActivityAction action, string entity, string? oldValue = null, string? newValue = null)
    {
        Activity.Add(new ActivityEntry
        {
            BoardId = boardId,
            CardId = cardId,
            Timestamp = Now,
            Action = action,
            Entity = entity,
            OldValue = oldValue,
            NewValue = newValue,
        });
    }
}
