using System.Text.Json;
using Microsoft.JSInterop;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>Loads and saves <see cref="NotepadSettings"/> in localStorage.</summary>
public sealed class SettingsService(IJSRuntime js) : IAsyncDisposable
{
    public const string StorageKey = "sotolabs.notepad.settings";

    private IJSObjectReference? module;

    public NotepadSettings Current { get; private set; } = new();

    /// <summary>False when localStorage is unavailable (private browsing, blocked storage).</summary>
    public bool CanPersist { get; private set; } = true;

    public event Action? Changed;

    private async Task<IJSObjectReference> ModuleAsync() =>
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/notepad/storage.js");

    public async Task LoadAsync()
    {
        var m = await ModuleAsync();
        var json = await m.InvokeAsync<string?>("getItem", StorageKey);
        Current = Parse(json);
    }

    /// <summary>Parses stored settings, falling back to defaults for missing or corrupt data.</summary>
    public static NotepadSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new NotepadSettings();
        try
        {
            return (JsonSerializer.Deserialize<NotepadSettings>(json, JsonDefaults.Storage) ?? new NotepadSettings()).Normalize();
        }
        catch (JsonException)
        {
            return new NotepadSettings();
        }
    }

    public static string Serialize(NotepadSettings settings) => JsonSerializer.Serialize(settings, JsonDefaults.Storage);

    public async Task UpdateAsync(Action<NotepadSettings> change)
    {
        var next = Current.Clone();
        change(next);
        Current = next.Normalize();
        await SaveAsync();
        Changed?.Invoke();
    }

    public async Task ResetAsync()
    {
        Current = new NotepadSettings();
        var m = await ModuleAsync();
        await m.InvokeAsync<bool>("removeItem", StorageKey);
        Changed?.Invoke();
    }

    private async Task SaveAsync()
    {
        var m = await ModuleAsync();
        CanPersist = await m.InvokeAsync<bool>("setItem", StorageKey, Serialize(Current));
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
