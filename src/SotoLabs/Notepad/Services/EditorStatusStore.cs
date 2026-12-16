using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>
/// Latest caret/selection state of the active editor. The status bar subscribes directly, so
/// caret movement re-renders only the status bar instead of the whole page.
/// </summary>
public sealed class EditorStatusStore
{
    public EditorState Current { get; private set; } = EditorState.Empty;

    public event Action? Changed;

    public void Update(EditorState state)
    {
        if (state == Current) return;
        Current = state;
        Changed?.Invoke();
    }

    public void Reset()
    {
        Current = EditorState.Empty;
        Changed?.Invoke();
    }
}
