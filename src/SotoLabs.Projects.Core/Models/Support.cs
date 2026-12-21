namespace SotoLabs.Projects.Core.Models;

public static class Ids
{
    /// <summary>A new random, URL-safe id (22 chars of base64url-encoded GUID bytes).</summary>
    public static string New()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}

/// <summary>Named colors used by labels, workspaces, boards and covers. The UI maps keys to CSS variables.</summary>
public static class Palette
{
    public static readonly IReadOnlyList<string> Keys =
        ["green", "yellow", "orange", "red", "purple", "blue", "sky", "lime", "pink", "gray", "teal", "indigo"];

    public static bool IsValid(string? key) => key is not null && Keys.Contains(key);

    public static string OrDefault(string? key, string fallback = "blue") => IsValid(key) ? key! : fallback;
}

/// <summary>A reusable board blueprint. Built-in templates are code; custom ones are persisted.</summary>
public sealed class BoardTemplate : IEntity
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsBuiltIn { get; set; }
    public string BackgroundColor { get; set; } = "blue";
    public List<string> Lists { get; set; } = [];
    public List<Label> Labels { get; set; } = [];
    public List<CustomFieldDefinition> CustomFields { get; set; } = [];
    /// <summary>Rules. List ids refer to list indexes as strings ("0", "1"...) inside templates.</summary>
    public List<AutomationRule> Rules { get; set; } = [];
    public List<TemplateCard> Cards { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class TemplateCard
{
    public int ListIndex { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Label ids, which refer to the template's own labels.</summary>
    public List<string> LabelIds { get; set; } = [];
    public Priority Priority { get; set; }
    /// <summary>Subtask titles and notes (status, dates and ids are not part of a template).</summary>
    public List<Subtask> Subtasks { get; set; } = [];
    public List<Checklist> Checklists { get; set; } = [];
}

/// <summary>Application-wide settings stored in IndexedDB (and included in backups).</summary>
public sealed class AppSettings
{
    /// <summary>Largest allowed attachment, in bytes.</summary>
    public long MaxAttachmentBytes { get; set; } = 10 * 1024 * 1024;
    /// <summary>How many undo steps to keep.</summary>
    public int UndoDepth { get; set; } = 50;
}

/// <summary>Light per-device preferences, stored in LocalStorage.</summary>
public sealed class Preferences
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public bool SidebarCollapsed { get; set; }
    public List<string> RecentBoardIds { get; set; } = [];
    public bool CompactCards { get; set; }
}

public enum ThemeMode
{
    System,
    Light,
    Dark,
}
