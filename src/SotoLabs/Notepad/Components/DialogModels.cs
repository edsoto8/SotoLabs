namespace SotoLabs.Notepad.Components;

/// <summary>A button in a <see cref="MessageDialog"/>.</summary>
public sealed record DialogButton(string Id, string Label, bool IsPrimary = false);

/// <summary>A pending question shown by <see cref="MessageDialog"/>; completes with the chosen button id.</summary>
public sealed class DialogRequest
{
    public const string Cancel = "cancel";

    public required string Title { get; init; }
    public required string Message { get; init; }
    public required IReadOnlyList<DialogButton> Buttons { get; init; }
    public bool IsAlert { get; init; }
    public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}
