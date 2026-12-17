using System.Text.Json;
using System.Text.Json.Serialization;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Core.ImportExport;

/// <summary>What an export contains.</summary>
public enum ExportScope
{
    /// <summary>One board with its lists, cards and activity.</summary>
    Board,
    /// <summary>One workspace with all its boards.</summary>
    Workspace,
    /// <summary>Everything: all workspaces, custom templates and app settings (a full backup).</summary>
    All,
}

/// <summary>
/// The SotoLabs Projects export file. Archived records are included (an export is a backup). Unknown
/// extra properties, such as a <c>files</c> array a JavaScript layer appends for full backups, are
/// ignored when reading.
/// </summary>
public sealed class ExportDocument
{
    public const string FormatName = "sotolabs-projects";

    public string Format { get; set; } = FormatName;
    public int SchemaVersion { get; set; } = DataMigrator.CurrentVersion;
    public DateTimeOffset ExportedAt { get; set; }
    /// <summary>"board", "workspace" or "all".</summary>
    public string Scope { get; set; } = "all";
    public List<Workspace> Workspaces { get; set; } = [];
    public List<Board> Boards { get; set; } = [];
    public List<BoardList> Lists { get; set; } = [];
    public List<TaskCard> Cards { get; set; } = [];
    public List<ActivityEntry> Activity { get; set; } = [];
    /// <summary>Custom (not built-in) templates. Only in "all" exports.</summary>
    public List<BoardTemplate> Templates { get; set; } = [];
    /// <summary>App settings. Only in "all" exports.</summary>
    public AppSettings? Settings { get; set; }

    public static string ScopeName(ExportScope scope) => scope switch
    {
        ExportScope.Board => "board",
        ExportScope.Workspace => "workspace",
        _ => "all",
    };

    public static ExportScope? ParseScope(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "board" => ExportScope.Board,
        "workspace" => ExportScope.Workspace,
        "all" => ExportScope.All,
        _ => null,
    };
}

/// <summary>
/// Source-generated JSON metadata for import/export (trim-safe, no reflection). Same conventions as
/// <see cref="ProjectJsonContext"/>, written indented because export files are meant to be readable.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    WriteIndented = true)]
[JsonSerializable(typeof(ExportDocument))]
[JsonSerializable(typeof(StoreSnapshot))]
[JsonSerializable(typeof(Workspace))]
[JsonSerializable(typeof(Board))]
[JsonSerializable(typeof(BoardList))]
[JsonSerializable(typeof(TaskCard))]
[JsonSerializable(typeof(BoardTemplate))]
[JsonSerializable(typeof(ActivityEntry))]
[JsonSerializable(typeof(AppSettings))]
public sealed partial class ImportExportJsonContext : JsonSerializerContext;
