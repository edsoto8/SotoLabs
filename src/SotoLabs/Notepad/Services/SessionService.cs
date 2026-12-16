using System.Text.Json;
using Microsoft.JSInterop;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>
/// Session recovery metadata (IndexedDB) and the recent files list (localStorage). Saving to
/// IndexedDB is never treated as saving the file: it only lets Notepad restore tabs.
/// </summary>
public sealed class SessionService(IJSRuntime js) : IAsyncDisposable
{
    public const string RecentKey = "sotolabs.notepad.recent";
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    private IJSObjectReference? module;
    private CancellationTokenSource? pendingSave;

    public string SessionKey { get; set; } = "main";

    public RecentFilesList Recent { get; } = new();

    private async Task<IJSObjectReference> ModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/notepad/storage.js");

    public static string Serialize(EditorSession session) => JsonSerializer.Serialize(session, JsonDefaults.Storage);

    public static EditorSession? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var session = JsonSerializer.Deserialize<EditorSession>(json, JsonDefaults.Storage);
            if (session is null || session.SchemaVersion > EditorSession.CurrentSchemaVersion) return null;
            session.Documents = (session.Documents ?? []).Where(d => d is not null && !string.IsNullOrEmpty(d.Id)).DistinctBy(d => d.Id).ToList();
            session.ClosedDocuments = (session.ClosedDocuments ?? []).Where(d => d is not null && !string.IsNullOrEmpty(d.Id)).DistinctBy(d => d.Id).ToList();
            return session;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task<EditorSession?> LoadAsync()
    {
        var m = await ModuleAsync();
        return Deserialize(await m.InvokeAsync<string?>("loadSessionMeta", SessionKey));
    }

    /// <summary>Debounced save; the snapshot is taken when the delay elapses.</summary>
    public void ScheduleSave(Func<EditorSession> snapshot)
    {
        pendingSave?.Cancel();
        var cts = pendingSave = new CancellationTokenSource();
        _ = SaveLaterAsync(snapshot, cts.Token);
    }

    private async Task SaveLaterAsync(Func<EditorSession> snapshot, CancellationToken token)
    {
        try
        {
            await Task.Delay(SaveDelay, token);
            if (token.IsCancellationRequested) return;
            await SaveNowAsync(snapshot());
        }
        catch (TaskCanceledException)
        {
        }
        catch (JSDisconnectedException)
        {
        }
    }

    public async Task<bool> SaveNowAsync(EditorSession session)
    {
        var snapshotTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var m = await ModuleAsync();
        var ok = await m.InvokeAsync<bool>("saveSessionMeta", SessionKey, Serialize(session));
        var keep = session.Documents.Select(d => d.Id).Concat(session.ClosedDocuments.Select(d => d.Id)).ToArray();
        // Records written after the snapshot (documents opened meanwhile) are left alone.
        await m.InvokeVoidAsync("pruneSession", SessionKey, keep, snapshotTime);
        return ok;
    }

    public void CancelPendingSave() => pendingSave?.Cancel();

    public async Task<bool> ClearCurrentAsync()
    {
        CancelPendingSave();
        var m = await ModuleAsync();
        return await m.InvokeAsync<bool>("clearSession", SessionKey);
    }

    public async Task<bool> ClearAllAsync()
    {
        CancelPendingSave();
        var m = await ModuleAsync();
        return await m.InvokeAsync<bool>("clearAllSessions");
    }

    public async Task PruneStaleWindowsAsync()
    {
        var m = await ModuleAsync();
        await m.InvokeAsync<bool>("pruneStaleSessions", SessionKey, (long)TimeSpan.FromDays(30).TotalMilliseconds);
    }

    // ---- Recent files ----

    public async Task LoadRecentAsync()
    {
        var m = await ModuleAsync();
        var json = await m.InvokeAsync<string?>("getItem", RecentKey);
        try
        {
            Recent.Load(string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<List<RecentFile>>(json, JsonDefaults.Storage));
        }
        catch (JsonException)
        {
            Recent.Load(null);
        }
    }

    public async Task<IReadOnlyList<string>> TouchRecentAsync(RecentFile file)
    {
        var evicted = Recent.Touch(file);
        await SaveRecentAsync();
        return evicted;
    }

    public async Task RemoveRecentAsync(string id)
    {
        Recent.Remove(id);
        await SaveRecentAsync();
    }

    public async Task ClearRecentAsync()
    {
        Recent.Clear();
        var m = await ModuleAsync();
        await m.InvokeAsync<bool>("removeItem", RecentKey);
    }

    private async Task SaveRecentAsync()
    {
        var m = await ModuleAsync();
        await m.InvokeAsync<bool>("setItem", RecentKey, JsonSerializer.Serialize(Recent.Entries, JsonDefaults.Storage));
    }

    public async ValueTask DisposeAsync()
    {
        pendingSave?.Cancel();
        if (module is null) return;
        try
        {
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }

        module = null;
    }
}
