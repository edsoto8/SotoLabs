using System.Text.Json;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;

namespace SotoLabs.Projects.Services;

public enum ToastKind
{
    Info,
    Success,
    Error,
}

public sealed record Toast(int Id, string Message, ToastKind Kind, string? ActionLabel, Func<Task>? Action);

public sealed record ConfirmRequest(string Title, string Message, string ConfirmLabel, bool Danger, string? RequireText, TaskCompletionSource<bool> Result);

/// <summary>
/// UI-only state shared by components: preferences, per-board view and filters, open dialogs, toasts and
/// confirmations. Business data lives in <see cref="Core.State.ProjectStore"/>, never here.
/// </summary>
public sealed class UiState(ProjectsJs js)
{
    private const string PreferencesKey = "sotolabs.projects.preferences";
    private readonly Dictionary<string, CardFilter> filters = [];
    private readonly Dictionary<string, BoardView> views = [];
    private int nextToastId = 1;

    public Preferences Preferences { get; private set; } = new();
    public bool SystemDark { get; set; }

    public string EffectiveTheme => Preferences.Theme switch
    {
        ThemeMode.Dark => "dark",
        ThemeMode.Light => "light",
        _ => SystemDark ? "dark" : "light",
    };

    public string? OpenCardId { get; private set; }
    public bool SearchOpen { get; set; }
    public bool ShortcutsOpen { get; set; }
    public bool FiltersOpen { get; set; }
    public List<Toast> Toasts { get; } = [];
    public ConfirmRequest? Confirmation { get; private set; }

    /// <summary>The list that "N" adds a card to on the current board.</summary>
    public string? SelectedListId { get; set; }

    /// <summary>Set by the board page so the global "N" shortcut can open the composer.</summary>
    public Func<Task>? NewCardHandler { get; set; }

    public event Action? Changed;

    public void Notify() => Changed?.Invoke();

    public async Task LoadPreferencesAsync()
    {
        try
        {
            var json = await js.GetItem(PreferencesKey);
            if (!string.IsNullOrEmpty(json))
                Preferences = JsonSerializer.Deserialize(json, InteropJsonContext.Default.Preferences) ?? new Preferences();
            SystemDark = await js.Call<bool>("prefersDark");
        }
        catch (JsonException)
        {
            Preferences = new Preferences();
        }
    }

    public async Task SavePreferencesAsync()
    {
        await js.SetItem(PreferencesKey, JsonSerializer.Serialize(Preferences, InteropJsonContext.Default.Preferences));
        Notify();
    }

    public async Task SetThemeAsync(ThemeMode mode)
    {
        Preferences.Theme = mode;
        await js.Call("setThemeAttribute", EffectiveTheme);
        await SavePreferencesAsync();
    }

    /// <summary>On narrow screens the sidebar is a drawer over the content; closed by default, not saved.</summary>
    public bool MobileSidebarOpen { get; private set; }

    public void SetMobileSidebar(bool open)
    {
        if (MobileSidebarOpen == open) return;
        MobileSidebarOpen = open;
        Changed?.Invoke();
    }

    public async Task ToggleSidebarAsync()
    {
        Preferences.SidebarCollapsed = !Preferences.SidebarCollapsed;
        await SavePreferencesAsync();
    }

    public async Task NoteBoardOpenedAsync(string boardId)
    {
        Preferences.RecentBoardIds.Remove(boardId);
        Preferences.RecentBoardIds.Insert(0, boardId);
        if (Preferences.RecentBoardIds.Count > 12) Preferences.RecentBoardIds.RemoveRange(12, Preferences.RecentBoardIds.Count - 12);
        await SavePreferencesAsync();
    }

    public CardFilter FilterFor(string boardId)
    {
        if (!filters.TryGetValue(boardId, out var filter)) filters[boardId] = filter = new CardFilter();
        return filter;
    }

    public BoardView ViewFor(Board board) => views.TryGetValue(board.Id, out var view) ? view : board.Settings.DefaultView;

    public void SetView(string boardId, BoardView view)
    {
        views[boardId] = view;
        Notify();
    }

    public void OpenCard(string? cardId)
    {
        OpenCardId = cardId;
        Notify();
    }

    public void ShowToast(string message, ToastKind kind = ToastKind.Info, string? actionLabel = null, Func<Task>? action = null)
    {
        var toast = new Toast(nextToastId++, message, kind, actionLabel, action);
        Toasts.Add(toast);
        if (Toasts.Count > 4) Toasts.RemoveAt(0);
        Notify();
        _ = DismissLater(toast, kind == ToastKind.Error ? 8000 : 5000);
    }

    private async Task DismissLater(Toast toast, int ms)
    {
        await Task.Delay(ms);
        DismissToast(toast.Id);
    }

    public void DismissToast(int id)
    {
        if (Toasts.RemoveAll(t => t.Id == id) > 0) Notify();
    }

    /// <summary>Asks the user to confirm. With <paramref name="requireText"/> the user must type that text first.</summary>
    public Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Delete", bool danger = true, string? requireText = null)
    {
        Confirmation?.Result.TrySetResult(false);
        var request = new ConfirmRequest(title, message, confirmLabel, danger, requireText, new TaskCompletionSource<bool>());
        Confirmation = request;
        Notify();
        return request.Result.Task;
    }

    public void ResolveConfirmation(bool confirmed)
    {
        var request = Confirmation;
        Confirmation = null;
        request?.Result.TrySetResult(confirmed);
        Notify();
    }

    /// <summary>True when a modal dialog is open (board shortcuts are then mostly disabled).</summary>
    public bool AnyDialogOpen => OpenCardId is not null || SearchOpen || ShortcutsOpen || Confirmation is not null;
}
