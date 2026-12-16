using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SotoLabs.Projects.Core.State;

namespace SotoLabs.Projects.Services;

/// <summary>Thin typed wrapper over <c>projects.js</c>. All browser access goes through here.</summary>
public sealed class ProjectsJs(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? module;

    private Task<IJSObjectReference> Module =>
        module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/SotoLabs.Projects/projects.js").AsTask();

    public async ValueTask<T> Call<T>(string name, params object?[] args) => await (await Module).InvokeAsync<T>(name, args);

    public async ValueTask Call(string name, params object?[] args) => await (await Module).InvokeVoidAsync(name, args);

    public ValueTask<string> LoadAll() => Call<string>("loadAll");

    public async ValueTask<WriteResult> WriteBatch(string payload) =>
        JsonSerializer.Deserialize(await Call<JsonElement>("writeBatch", payload), InteropJsonContext.Default.WriteResult) ?? new WriteResult();

    public ValueTask<StorageInfo> StorageInfo() => Call<StorageInfo>("storageInfo");

    public ValueTask<bool> RequestPersistence() => Call<bool>("requestPersistence");

    public ValueTask<List<StoredFile>> StoreInputFiles(ElementReference input, long maxBytes, IEnumerable<string> extensions) =>
        Call<List<StoredFile>>("storeInputFiles", input, maxBytes, extensions.ToArray());

    public ValueTask<string?> ReadInputText(ElementReference input) => Call<string?>("readInputText", input);

    /// <summary>Reads a JSON import file; embedded attachment files stay in JavaScript (see restorePendingImportFiles).</summary>
    public async ValueTask<PickedText?> ReadImportFile(ElementReference input)
    {
        var json = await Call<string?>("readImportFile", input);
        return json is null ? null : JsonSerializer.Deserialize(json, InteropJsonContext.Default.PickedText);
    }

    public ValueTask DownloadText(string name, string text, string mime) => Call("downloadText", name, text, mime);

    public ValueTask<bool> CopyText(string text) => Call<bool>("copyText", text);

    public ValueTask<string?> GetItem(string key) => Call<string?>("getItem", key);

    public ValueTask<bool> SetItem(string key, string value) => Call<bool>("setItem", key, value);

    public ValueTask RemoveItem(string key) => Call("removeItem", key);

    public ValueTask Focus(string selector) => Call("focus", selector);

    public async ValueTask DisposeAsync()
    {
        if (module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await (await module).DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
            }
        }
    }
}

public sealed class WriteResult
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Message { get; set; }
    public List<string>? Conflicts { get; set; }
    public Dictionary<string, long>? Revs { get; set; }
}

public sealed class StorageInfo
{
    public double Usage { get; set; }
    public double Quota { get; set; }
    public bool Persisted { get; set; }
    public bool Supported { get; set; }
}

public sealed class StoredFile
{
    public bool Ok { get; set; }
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public long Size { get; set; }
    public string? Error { get; set; }
}

public sealed class LoadedData
{
    public StoreSnapshot Snapshot { get; set; } = new();
    public Dictionary<string, long> Revs { get; set; } = [];
    public int SchemaVersion { get; set; }
}

public sealed class PickedText
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Text { get; set; } = "";
    /// <summary>Files embedded in a backup, kept in JavaScript until restored.</summary>
    public int FileCount { get; set; }
}

/// <summary>One record write sent to IndexedDB. <c>Data</c> is the entity's JSON, embedded raw.</summary>
public sealed class PutOp
{
    public string Store { get; set; } = "";
    public string Id { get; set; } = "";
    public long Rev { get; set; }
    public JsonElement Data { get; set; }
}

public sealed class DeleteOp
{
    public string Store { get; set; } = "";
    public string Id { get; set; } = "";
    public long Rev { get; set; }
}

public sealed class BatchPayload
{
    public List<PutOp> Puts { get; set; } = [];
    public List<DeleteOp> Deletes { get; set; } = [];
    public List<Core.Models.ActivityEntry> Activity { get; set; } = [];
    public Core.Models.AppSettings? Settings { get; set; }
    public int SchemaVersion { get; set; }
    public bool ClearActivity { get; set; }
    public bool Force { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(WriteResult))]
[JsonSerializable(typeof(LoadedData))]
[JsonSerializable(typeof(BatchPayload))]
[JsonSerializable(typeof(PickedText))]
[JsonSerializable(typeof(Core.Models.Preferences))]
internal sealed partial class InteropJsonContext : JsonSerializerContext;
