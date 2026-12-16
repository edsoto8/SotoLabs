using System.Text.Json;
using System.Text.Json.Serialization;
using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.State;

/// <summary>
/// Source-generated JSON metadata for every persisted type. Source generation keeps serialization
/// trim-safe in the published WebAssembly app and avoids reflection cost.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(Workspace))]
[JsonSerializable(typeof(Board))]
[JsonSerializable(typeof(BoardList))]
[JsonSerializable(typeof(TaskCard))]
[JsonSerializable(typeof(BoardTemplate))]
[JsonSerializable(typeof(ActivityEntry))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Preferences))]
[JsonSerializable(typeof(StoreSnapshot))]
[JsonSerializable(typeof(List<Workspace>))]
[JsonSerializable(typeof(List<Board>))]
[JsonSerializable(typeof(List<BoardList>))]
[JsonSerializable(typeof(List<TaskCard>))]
[JsonSerializable(typeof(List<BoardTemplate>))]
[JsonSerializable(typeof(List<ActivityEntry>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class ProjectJsonContext : JsonSerializerContext;

public static class ProjectJson
{
    public static ProjectJsonContext Context => ProjectJsonContext.Default;

    public static string Serialize(IEntity entity) => entity switch
    {
        Workspace w => JsonSerializer.Serialize(w, Context.Workspace),
        Board b => JsonSerializer.Serialize(b, Context.Board),
        BoardList l => JsonSerializer.Serialize(l, Context.BoardList),
        TaskCard c => JsonSerializer.Serialize(c, Context.TaskCard),
        BoardTemplate t => JsonSerializer.Serialize(t, Context.BoardTemplate),
        _ => throw new NotSupportedException(entity.GetType().Name),
    };

    public static IEntity Deserialize(EntityKind kind, string json) => kind switch
    {
        EntityKind.Workspace => JsonSerializer.Deserialize(json, Context.Workspace)!,
        EntityKind.Board => JsonSerializer.Deserialize(json, Context.Board)!,
        EntityKind.List => JsonSerializer.Deserialize(json, Context.BoardList)!,
        EntityKind.Card => JsonSerializer.Deserialize(json, Context.TaskCard)!,
        EntityKind.Template => JsonSerializer.Deserialize(json, Context.BoardTemplate)!,
        _ => throw new NotSupportedException(kind.ToString()),
    };

    public static T Clone<T>(T entity) where T : class, IEntity =>
        (T)Deserialize(KindOf(entity), Serialize(entity));

    public static EntityKind KindOf(IEntity entity) => entity switch
    {
        Workspace => EntityKind.Workspace,
        Board => EntityKind.Board,
        BoardList => EntityKind.List,
        TaskCard => EntityKind.Card,
        BoardTemplate => EntityKind.Template,
        _ => throw new NotSupportedException(entity.GetType().Name),
    };

    /// <summary>The IndexedDB object store name for a kind.</summary>
    public static string StoreName(EntityKind kind) => kind switch
    {
        EntityKind.Workspace => "workspaces",
        EntityKind.Board => "boards",
        EntityKind.List => "lists",
        EntityKind.Card => "cards",
        EntityKind.Template => "templates",
        _ => throw new NotSupportedException(kind.ToString()),
    };
}

/// <summary>All application data at once: what the store loads from IndexedDB and what a backup contains.</summary>
public sealed class StoreSnapshot
{
    public List<Workspace> Workspaces { get; set; } = [];
    public List<Board> Boards { get; set; } = [];
    public List<BoardList> Lists { get; set; } = [];
    public List<TaskCard> Cards { get; set; } = [];
    public List<BoardTemplate> Templates { get; set; } = [];
    public List<ActivityEntry> Activity { get; set; } = [];
    public AppSettings Settings { get; set; } = new();
}
