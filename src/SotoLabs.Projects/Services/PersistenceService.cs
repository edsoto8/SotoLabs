using System.Text.Json;
using Microsoft.JSInterop;
using SotoLabs.Projects.Core.Models;
using SotoLabs.Projects.Core.Services;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Services;

public enum SaveState
{
    /// <summary>Nothing loaded yet.</summary>
    Loading,
    Saved,
    /// <summary>Changes are waiting for the debounce.</summary>
    Pending,
    Saving,
    Failed,
    /// <summary>Another tab changed the same records; this tab stopped saving until it reloads.</summary>
    Conflict,
}

/// <summary>
/// Saves the store to IndexedDB incrementally: only records changed since the last save are written,
/// in one transaction, shortly after each change. Each record carries a revision so a stale tab cannot
/// silently overwrite newer data written by another tab.
/// </summary>
public sealed class PersistenceService : IAsyncDisposable
{
    public const int SchemaVersion = 1;
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly ProjectStore store;
    private readonly ProjectsJs js;
    private readonly Dictionary<string, long> revs = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private DotNetObjectReference<PersistenceService>? selfRef;
    private CancellationTokenSource? debounce;
    private bool externalChangePending;
    private bool reloadAfterSave;

    public PersistenceService(ProjectStore store, ProjectsJs js)
    {
        this.store = store;
        this.js = js;
        store.Dirtied += OnDirtied;
    }

    public SaveState State { get; private set; } = SaveState.Loading;
    public string? LastError { get; private set; }
    public DateTimeOffset? LastSavedAt { get; private set; }
    public bool IsLoaded { get; private set; }
    public string? LoadError { get; private set; }

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public event Action? StateChanged;

    /// <summary>Raised when another tab saved changes and this tab reloaded them.</summary>
    public event Action? ReloadedFromOtherTab;

    /// <summary>Loads everything from IndexedDB into the store. Safe to call once per app start.</summary>
    public async Task LoadAsync()
    {
        try
        {
            var json = await js.LoadAll();
            var loaded = Parse(json);
            ApplyLoaded(loaded);
            IsLoaded = true;
            SetState(SaveState.Saved);
            selfRef ??= DotNetObjectReference.Create(this);
            await js.Call("connectLifecycle", selfRef);
        }
        catch (Exception ex) when (ex is JSException or JsonException or InvalidOperationException)
        {
            LoadError = ex.Message;
            LastError = ex.Message;
            SetState(SaveState.Failed);
        }
    }

    private static LoadedData Parse(string json) =>
        JsonSerializer.Deserialize(json, InteropJsonContext.Default.LoadedData) ?? new LoadedData();

    private void ApplyLoaded(LoadedData loaded)
    {
        if (loaded.SchemaVersion > SchemaVersion)
            throw new InvalidOperationException("This data was saved by a newer version of the app. Reload the page to get the latest version.");
        revs.Clear();
        foreach (var (key, rev) in loaded.Revs) revs[key] = rev;
        store.Load(loaded.Snapshot);
    }

    private void OnDirtied()
    {
        if (!IsLoaded || State == SaveState.Conflict) return;
        SetState(SaveState.Pending);
        debounce?.Cancel();
        debounce = new CancellationTokenSource();
        ScheduleFlush(debounce.Token);
    }

    private async void ScheduleFlush(CancellationToken token)
    {
        try
        {
            await js.Call("setUnsaved", true);
            await Task.Delay(Debounce, token);
            await FlushAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is JSException or JsonException or InvalidOperationException)
        {
            LastError = ex.Message;
            SetState(SaveState.Failed);
        }
    }

    [JSInvokable]
    public Task FlushNow() => FlushAsync();

    /// <summary>Writes all pending changes. Returns true when everything is saved.</summary>
    public async Task<bool> FlushAsync(bool force = false)
    {
        if (!IsLoaded) return false;
        var reloaded = false;
        await gate.WaitAsync();
        try
        {
            if (State == SaveState.Conflict && !force) return false;
            if (!store.HasPendingChanges)
            {
                if (State != SaveState.Failed || force) SetState(SaveState.Saved);
                return true;
            }
            var batch = store.TakeDirty();
            var payload = BuildPayload(batch, force);
            SetState(SaveState.Saving);
            WriteResult result;
            try
            {
                result = await js.WriteBatch(JsonSerializer.Serialize(payload, InteropJsonContext.Default.BatchPayload));
            }
            catch (Exception ex) when (ex is JSException or TaskCanceledException)
            {
                result = new WriteResult { Ok = false, Error = "exception", Message = ex.Message };
            }

            if (result.Ok)
            {
                foreach (var (key, rev) in result.Revs ?? [])
                {
                    if (rev == 0) revs.Remove(key);
                    else revs[key] = rev;
                }
                if (payload.ClearActivity) store.ReplacedAll = false;
                LastSavedAt = DateTimeOffset.Now;
                LastError = null;
                var more = store.HasPendingChanges;
                if (!more && reloadAfterSave)
                {
                    // Another tab saved while we had unsaved changes: pick up its changes now that ours are stored.
                    reloadAfterSave = false;
                    var loaded = Parse(await js.LoadAll());
                    if (store.HasPendingChanges)
                    {
                        // The user changed something while we were reading: keep it, save it, and reload after that.
                        reloadAfterSave = true;
                        more = true;
                    }
                    else
                    {
                        ApplyLoaded(loaded);
                        reloaded = true;
                    }
                }
                SetState(more ? SaveState.Pending : SaveState.Saved);
                if (!more) await js.Call("setUnsaved", false);
                if (more) _ = FlushLater();
                return !more;
            }

            store.ReturnBatch(batch);
            LastError = result.Message ?? result.Error ?? "Unknown storage error.";
            SetState(result.Error == "conflict" ? SaveState.Conflict : SaveState.Failed);
            return false;
        }
        finally
        {
            gate.Release();
            if (reloaded) ReloadedFromOtherTab?.Invoke();
        }
    }

    private async Task FlushLater()
    {
        await Task.Delay(Debounce);
        await FlushAsync();
    }

    private BatchPayload BuildPayload(PersistBatch batch, bool force)
    {
        var payload = new BatchPayload
        {
            SchemaVersion = SchemaVersion,
            Force = force,
            ClearActivity = store.ReplacedAll,
            Settings = batch.SettingsChanged ? store.Settings : null,
            Activity = batch.Activity.ToList(),
        };
        foreach (var (kind, id, json) in batch.Puts)
        {
            var name = ProjectJson.StoreName(kind);
            using var doc = JsonDocument.Parse(json);
            payload.Puts.Add(new PutOp { Store = name, Id = id, Rev = revs.GetValueOrDefault(name + "/" + id), Data = doc.RootElement.Clone() });
        }
        foreach (var (kind, id) in batch.Deletes)
        {
            var name = ProjectJson.StoreName(kind);
            payload.Deletes.Add(new DeleteOp { Store = name, Id = id, Rev = revs.GetValueOrDefault(name + "/" + id) });
        }
        return payload;
    }

    /// <summary>Called by JS when another tab saved. Reloads unless this tab has unsaved changes.</summary>
    [JSInvokable]
    public async Task OnExternalChange()
    {
        if (externalChangePending) return;
        externalChangePending = true;
        try
        {
            await Task.Delay(50);
            await gate.WaitAsync();
            try
            {
                if (store.HasPendingChanges || State is SaveState.Saving or SaveState.Pending)
                {
                    // Our own save goes first (a real conflict is detected by revision); then we reload.
                    reloadAfterSave = true;
                    return;
                }
                var loaded = Parse(await js.LoadAll());
                if (store.HasPendingChanges)
                {
                    // Changed while we were reading: applying the load now would throw that change away.
                    reloadAfterSave = true;
                    return;
                }
                ApplyLoaded(loaded);
                SetState(SaveState.Saved);
            }
            finally
            {
                gate.Release();
            }
            ReloadedFromOtherTab?.Invoke();
        }
        catch (Exception ex) when (ex is JSException or JsonException or InvalidOperationException)
        {
            LastError = ex.Message;
            SetState(SaveState.Failed);
        }
        finally
        {
            externalChangePending = false;
        }
    }

    /// <summary>Discards unsaved local changes and reloads from storage (resolves a conflict).</summary>
    public async Task ReloadAsync()
    {
        await gate.WaitAsync();
        try
        {
            _ = store.TakeDirty();
            ApplyLoaded(Parse(await js.LoadAll()));
            LastError = null;
            SetState(SaveState.Saved);
            await js.Call("setUnsaved", false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Overwrites storage with this tab's version (resolves a conflict the other way).</summary>
    public async Task<bool> OverwriteAsync()
    {
        SetState(SaveState.Pending);
        return await FlushAsync(force: true);
    }

    /// <summary>Removes every record and file. The caller then re-seeds or reloads.</summary>
    public async Task ClearAllAsync()
    {
        await gate.WaitAsync();
        try
        {
            await js.Call("clearAll");
            revs.Clear();
            _ = store.TakeDirty();
            store.Load(new StoreSnapshot());
            SetState(SaveState.Saved);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Deletes stored files no card or board refers to. Run at startup, when undo history is empty.</summary>
    /// <summary>
    /// Deletes stored files that no card or board refers to. Another open tab may still need a file this tab
    /// does not know about (its undo history, or changes it has not saved yet), so the automatic clean-up at
    /// start-up passes <paramref name="minAge"/> and only removes files that were added long ago.
    /// </summary>
    public async Task<int> CollectGarbageFilesAsync(TimeSpan? minAge = null)
    {
        var referenced = new HashSet<string>();
        foreach (var card in store.Cards.Values)
        {
            foreach (var attachment in card.Attachments)
            {
                if (attachment.FileId is { } id) referenced.Add(id);
            }
        }
        foreach (var board in store.Boards.Values)
        {
            if (board.BackgroundImageFileId is { } id) referenced.Add(id);
        }
        var stored = await js.Call<string[]>("fileIds", minAge is { } age ? age.TotalMilliseconds : 0);
        var orphans = stored.Where(id => !referenced.Contains(id)).ToArray();
        if (orphans.Length > 0) await js.Call("deleteFiles", (object)orphans);
        return orphans.Length;
    }

    private void SetState(SaveState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        store.Dirtied -= OnDirtied;
        if (store.HasPendingChanges) await FlushAsync();
        selfRef?.Dispose();
    }
}
