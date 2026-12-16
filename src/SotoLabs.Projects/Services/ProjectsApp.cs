using Microsoft.Extensions.DependencyInjection;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Services;

/// <summary>
/// Starts the Projects app (load, first-run data, scheduled rules) and offers undo/redo with feedback.
/// Scheduled work (recurring cards, "overdue" rules) runs when the app opens and every minute while it
/// is open. Nothing runs while the app is closed.
/// </summary>
public sealed class ProjectsApp(ProjectStore store, PersistenceService persistence, WorkspaceService workspaces, UiState ui, ProjectsJs js) : IAsyncDisposable
{
    private static readonly TimeSpan SchedulerInterval = TimeSpan.FromMinutes(1);
    private Task? initialization;
    private PeriodicTimer? timer;

    public bool IsReady { get; private set; }
    public string? StartupError { get; private set; }
    public bool PersistenceGranted { get; private set; }

    public Task InitializeAsync() => initialization ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        await ui.LoadPreferencesAsync();
        await js.Call("setThemeAttribute", ui.EffectiveTheme);
        await persistence.LoadAsync();
        if (!persistence.IsLoaded)
        {
            StartupError = persistence.LoadError ?? "Could not open browser storage.";
            ui.Notify();
            return;
        }
        // Save the first-run sample data right away rather than after the usual short delay.
        if (workspaces.EnsureDefaultWorkspace()) await persistence.FlushAsync();
        RunScheduledWork();
        IsReady = true;
        ui.Notify();

        try
        {
            PersistenceGranted = await js.RequestPersistence();
            await persistence.CollectGarbageFilesAsync(TimeSpan.FromDays(7));
        }
        catch (Microsoft.JSInterop.JSException)
        {
            // Optional features; the app works without them.
        }
        _ = RunTimerAsync();
    }

    private async Task RunTimerAsync()
    {
        timer = new PeriodicTimer(SchedulerInterval);
        while (await timer.WaitForNextTickAsync())
        {
            RunScheduledWork();
        }
    }

    /// <summary>Generates due recurring cards and applies time-based rules.</summary>
    public void RunScheduledWork()
    {
        var created = RecurrenceService.Run(store);
        var changed = AutomationEngine.EvaluateTimeBased(store);
        if (created.Count > 0)
            ui.ShowToast(created.Count == 1 ? $"Recurring card created: {created[0].Title}" : $"{created.Count} recurring cards created.", ToastKind.Info);
        _ = changed;
    }

    public void Undo()
    {
        var label = store.UndoLabel;
        if (store.Undo()) ui.ShowToast($"Undid: {label}", ToastKind.Info, "Redo", () => { Redo(); return Task.CompletedTask; });
        else if (store.HistoryBlockedReason is { } reason) ui.ShowToast(reason, ToastKind.Error);
    }

    public void Redo()
    {
        var label = store.RedoLabel;
        if (store.Redo()) ui.ShowToast($"Redid: {label}", ToastKind.Info);
        else if (store.HistoryBlockedReason is { } reason) ui.ShowToast(reason, ToastKind.Error);
    }

    /// <summary>Shows a toast with an Undo button for the operation that just happened.</summary>
    public void ToastWithUndo(string message)
    {
        ui.ShowToast(message, ToastKind.Success, "Undo", () => { Undo(); return Task.CompletedTask; });
    }

    public ValueTask DisposeAsync()
    {
        timer?.Dispose();
        return ValueTask.CompletedTask;
    }
}

public static class ProjectsServiceCollectionExtensions
{
    /// <summary>Registers the Projects app. One store per browser tab (scoped = singleton in WebAssembly).</summary>
    public static IServiceCollection AddProjectsApp(this IServiceCollection services)
    {
        services.AddScoped<IClock, SystemClock>();
        services.AddScoped(sp => new ProjectStore(sp.GetRequiredService<IClock>()) { Automation = new AutomationEngine() });
        services.AddScoped<WorkspaceService>();
        services.AddScoped<BoardService>();
        services.AddScoped<ListService>();
        services.AddScoped<CardService>();
        services.AddScoped<TemplateService>();
        services.AddScoped<ProjectsJs>();
        services.AddScoped<PersistenceService>();
        services.AddScoped<UiState>();
        services.AddScoped<ProjectsApp>();
        return services;
    }
}
