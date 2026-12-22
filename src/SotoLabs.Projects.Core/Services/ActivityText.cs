using SotoLabs.Projects.Core.Models;

namespace SotoLabs.Projects.Core.Services;

/// <summary>Plain-text sentences for activity entries (rendered as text, never as HTML).</summary>
public static class ActivityText
{
    public static string Describe(ActivityEntry e) => e.Action switch
    {
        ActivityAction.CardCreated when e.OldValue is { } from => $"Created “{e.Entity}” in {e.NewValue} ({from})",
        ActivityAction.CardCreated => $"Created “{e.Entity}” in {e.NewValue}",
        ActivityAction.CardMoved => $"Moved “{e.Entity}” from {e.OldValue ?? "?"} to {e.NewValue}",
        ActivityAction.TitleChanged => $"Renamed “{e.OldValue}” to “{e.NewValue}”",
        ActivityAction.DescriptionChanged => $"Updated the description of “{e.Entity}”",
        ActivityAction.PriorityChanged => $"Changed priority of “{e.Entity}” from {e.OldValue} to {e.NewValue}",
        ActivityAction.LabelAdded => $"Added label {e.NewValue} to “{e.Entity}”",
        ActivityAction.LabelRemoved => $"Removed label {e.OldValue} from “{e.Entity}”",
        ActivityAction.DatesChanged => $"Changed dates of “{e.Entity}”: {Or(e.OldValue, "none")} → {Or(e.NewValue, "none")}",
        ActivityAction.ChecklistItemCompleted => $"Completed “{e.Entity}” in {e.NewValue}",
        ActivityAction.ChecklistItemReopened => $"Reopened “{e.Entity}” in {e.NewValue}",
        ActivityAction.CardCompleted => $"Marked “{e.Entity}” complete",
        ActivityAction.CardReopened => $"Marked “{e.Entity}” incomplete",
        ActivityAction.CardArchived => $"Archived “{e.Entity}”",
        ActivityAction.CardRestored => $"Restored “{e.Entity}”",
        ActivityAction.CommentAdded => $"Commented on “{e.Entity}”: {e.NewValue}",
        ActivityAction.AttachmentAdded => $"Attached {e.NewValue} to “{e.Entity}”",
        ActivityAction.AttachmentRemoved => $"Removed attachment {e.OldValue} from “{e.Entity}”",
        ActivityAction.ListCreated => $"Added list “{e.Entity}”",
        ActivityAction.ListArchived => $"Archived list “{e.Entity}”",
        ActivityAction.ListRestored => $"Restored list “{e.Entity}”",
        ActivityAction.BoardCreated when e.NewValue is { } template => $"Created board “{e.Entity}” from template {template}",
        ActivityAction.BoardCreated when e.OldValue is { } source => $"Created board “{e.Entity}” as a copy of {source}",
        ActivityAction.BoardCreated => $"Created board “{e.Entity}”",
        ActivityAction.AutomationApplied => $"Rule applied to “{e.Entity}”: {e.NewValue}",
        ActivityAction.RecurringCardCreated => $"Created recurring card “{e.Entity}” for {e.NewValue}",
        ActivityAction.CustomFieldChanged => $"Set {e.Entity}: {Or(e.OldValue, "empty")} → {Or(e.NewValue, "empty")}",
        ActivityAction.SubtaskAdded => $"Added subtask “{e.NewValue}” to “{e.Entity}”",
        ActivityAction.SubtaskStatusChanged => $"Subtask “{e.Entity}”: {e.OldValue} → {e.NewValue}",
        ActivityAction.SubtaskRemoved => $"Removed subtask “{e.OldValue}” from “{e.Entity}”",
        _ => $"{e.Action} {e.Entity}",
    };

    private static string Or(string? value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;
}
