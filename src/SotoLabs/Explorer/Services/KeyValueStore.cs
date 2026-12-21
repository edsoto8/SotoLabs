using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace SotoLabs.Explorer.Services;

/// <summary>JSON documents in browser storage (IndexedDB "kv"), plus small preferences (localStorage).</summary>
public interface IKeyValueStore
{
    Task<string?> GetAsync(string key);
    Task<bool> SetAsync(string key, string value);
    Task<bool> DeleteAsync(string key);
    Task<string?> GetPreferenceAsync(string key);
    Task<bool> SetPreferenceAsync(string key, string value);
    Task<bool> DeletePreferenceAsync(string key);
}

public static class ExplorerJson
{
    /// <summary>Enums by name so reordering an enum never corrupts stored data.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T? Deserialize<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}

public sealed class BrowserKeyValueStore(IJSRuntime js) : IKeyValueStore, IAsyncDisposable
{
    private IJSObjectReference? module;

    /// <summary>False after a write failed (private mode, quota, blocked storage).</summary>
    public bool Healthy { get; private set; } = true;

    private async Task<IJSObjectReference> ModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/explorer/db.js");

    public async Task<string?> GetAsync(string key) => await (await ModuleAsync()).InvokeAsync<string?>("kvGet", key);

    public async Task<bool> SetAsync(string key, string value) => Track(await (await ModuleAsync()).InvokeAsync<bool>("kvSet", key, value));

    public async Task<bool> DeleteAsync(string key) => await (await ModuleAsync()).InvokeAsync<bool>("kvDelete", key);

    public async Task<string?> GetPreferenceAsync(string key) => await (await ModuleAsync()).InvokeAsync<string?>("prefGet", key);

    public async Task<bool> SetPreferenceAsync(string key, string value) => Track(await (await ModuleAsync()).InvokeAsync<bool>("prefSet", key, value));

    public async Task<bool> DeletePreferenceAsync(string key) => await (await ModuleAsync()).InvokeAsync<bool>("prefRemove", key);

    public async Task<bool?> PersistStorageAsync() => await (await ModuleAsync()).InvokeAsync<bool?>("persistStorage");

    public async Task<StorageEstimate?> EstimateAsync() => await (await ModuleAsync()).InvokeAsync<StorageEstimate?>("storageEstimate");

    /// <summary>Deletes the whole File Explorer database (bookmarks, mounts, history, index).</summary>
    public async Task DestroyDatabaseAsync() => await (await ModuleAsync()).InvokeAsync<bool>("destroy");

    private bool Track(bool ok)
    {
        if (!ok) Healthy = false;
        return ok;
    }

    public async ValueTask DisposeAsync()
    {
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

public sealed record StorageEstimate(double Usage, double Quota);

/// <summary>In-memory store for tests.</summary>
public sealed class InMemoryKeyValueStore : IKeyValueStore
{
    public Dictionary<string, string> Documents { get; } = [];
    public Dictionary<string, string> Preferences { get; } = [];
    public bool FailWrites { get; set; }

    public Task<string?> GetAsync(string key) => Task.FromResult(Documents.GetValueOrDefault(key));

    public Task<bool> SetAsync(string key, string value)
    {
        if (FailWrites) return Task.FromResult(false);
        Documents[key] = value;
        return Task.FromResult(true);
    }

    public Task<bool> DeleteAsync(string key) => Task.FromResult(Documents.Remove(key));

    public Task<string?> GetPreferenceAsync(string key) => Task.FromResult(Preferences.GetValueOrDefault(key));

    public Task<bool> SetPreferenceAsync(string key, string value)
    {
        if (FailWrites) return Task.FromResult(false);
        Preferences[key] = value;
        return Task.FromResult(true);
    }

    public Task<bool> DeletePreferenceAsync(string key) => Task.FromResult(Preferences.Remove(key));
}
