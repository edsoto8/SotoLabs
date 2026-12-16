using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SotoLabs.Notepad.Models;

namespace SotoLabs.Notepad.Services;

/// <summary>What the browser editor reported about its environment at startup.</summary>
public sealed record EditorEnvironment
{
    public bool IsMac { get; init; }
    public string Session { get; init; } = "main";
    public bool IsSecondary { get; init; }
    public bool StorageAvailable { get; init; }
}

/// <summary>Display and behavior options applied to every editor textarea.</summary>
public sealed record EditorOptions
{
    public string FontCss { get; init; } = "";
    public double FontSizePt { get; init; } = 11;
    public string FontWeight { get; init; } = "400";
    public string FontStyle { get; init; } = "normal";
    public int TabWidth { get; init; } = 8;
    public bool WordWrap { get; init; } = true;
    public bool SpellCheck { get; init; } = true;
    public bool AutoCorrect { get; init; }

    /// <summary>Write text and caret positions to IndexedDB for session recovery.</summary>
    public bool Persist { get; init; }

    /// <summary>Warn before the page unloads with unsaved changes.</summary>
    public bool UnloadGuard { get; init; }

    public static EditorOptions From(NotepadSettings s, bool persist) => new()
    {
        FontCss = s.FontCss,
        FontSizePt = Math.Round(s.EffectiveFontSize, 2),
        FontWeight = s.FontWeightCss,
        FontStyle = s.FontStyleCss,
        TabWidth = s.TabWidth,
        WordWrap = s.WordWrap,
        SpellCheck = s.SpellCheck,
        AutoCorrect = s.AutoCorrect,
        Persist = persist,
        UnloadGuard = !persist,
    };
}

public sealed record CommandResult(bool Ok, string? Message);

public sealed record ElementRect(double Left, double Top, double Right, double Bottom, double Width, double Height);

/// <summary>Typed wrapper around <c>js/notepad/editor.js</c>.</summary>
public sealed class EditorInteropService(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? module;

    // Single-slot cache so repeated Find Next on an unchanged document does not re-copy its text.
    private string? cachedId;
    private int cachedVersion = -1;
    private string? cachedText;

    private IJSObjectReference Module => module ?? throw new InvalidOperationException("Editor not initialized.");


    public async Task<EditorEnvironment> InitAsync(ElementReference host, object callbacks, EditorOptions options, string requestedSession)
    {
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/notepad/editor.js");
        var shortcuts = KeyboardShortcuts.All.Select(s => new { combo = s.Combo, command = s.Command, editorOnly = s.EditorOnly });
        return await module.InvokeAsync<EditorEnvironment>("init", host, callbacks, options, shortcuts, requestedSession);
    }

    public ValueTask ApplyOptionsAsync(EditorOptions options) => Module.InvokeVoidAsync("applyOptions", options);

    public ValueTask SetModalAsync(bool open) => module?.InvokeVoidAsync("setModal", open) ?? ValueTask.CompletedTask;

    public ValueTask CreateDocumentAsync(string id, string name, string text, bool modified)
    {
        Invalidate(id);
        return Module.InvokeVoidAsync("createDocument", id, name, TextTransport.ToUtf16Bytes(text), modified);
    }

    /// <summary>Restores a stored document. Returns null if its text is gone, else whether it has unsaved changes.</summary>
    public ValueTask<bool?> RestoreDocumentAsync(string id, string name, bool modified) =>
        Module.InvokeAsync<bool?>("restoreDocument", id, name, modified);

    /// <summary>Ids of documents whose text differs from the last save, checked without delay.</summary>
    public ValueTask<string[]> GetModifiedDocumentsAsync() =>
        module?.InvokeAsync<string[]>("modifiedDocuments") ?? ValueTask.FromResult(Array.Empty<string>());

    public ValueTask RenameDocumentAsync(string id, string name) => Module.InvokeVoidAsync("renameDocument", id, name);

    /// <summary>Asks the editor to report every document's first line again (see OnFirstLineChanged).</summary>
    public ValueTask ReportFirstLinesAsync() => Module.InvokeVoidAsync("reportFirstLines");

    public ValueTask<bool> ActivateAsync(string id, bool focus) => Module.InvokeAsync<bool>("activate", id, focus);

    public ValueTask CloseDocumentAsync(string id, bool keepForReopen)
    {
        Invalidate(id);
        return Module.InvokeVoidAsync("closeDocument", id, keepForReopen);
    }

    /// <summary>Discards a closed tab's stored text (evicted from the recently closed list).</summary>
    public ValueTask ForgetClosedAsync(string id) => Module.InvokeVoidAsync("forgetClosed", id);

    public ValueTask ForgetAllClosedAsync() => Module.InvokeVoidAsync("forgetAllClosed");

    public ValueTask FocusTabAsync(string id) => module?.InvokeVoidAsync("focusTab", id) ?? ValueTask.CompletedTask;

    /// <summary>Gets the LF-normalized text and its version. Pass <paramref name="forSave"/> before saving.</summary>
    public async Task<(string Text, int Version)> GetTextAsync(string id, bool forSave = false)
    {
        if (!forSave && cachedId == id && cachedText is not null)
        {
            var version = await Module.InvokeAsync<int>("getVersion", id);
            if (version == cachedVersion) return (cachedText, version);
        }

        var bytes = await Module.InvokeAsync<byte[]>("getText", id, forSave);
        var result = TextTransport.FromVersionedBytes(bytes);
        cachedId = id;
        cachedVersion = result.Version;
        cachedText = result.Text;
        return result;
    }

    public ValueTask SetTextAsync(string id, string text, bool saved)
    {
        Invalidate(id);
        return Module.InvokeVoidAsync("setText", id, TextTransport.ToUtf16Bytes(text), saved);
    }

    public ValueTask MarkSavedAsync(string id, int version) => Module.InvokeVoidAsync("markSaved", id, version);

    public ValueTask ReleaseExtractAsync(string id) => Module.InvokeVoidAsync("releaseExtract", id);

    public ValueTask<EditorState?> GetStateAsync(string id) => Module.InvokeAsync<EditorState?>("getState", id);

    public ValueTask InsertAsync(string id, string text) => Module.InvokeVoidAsync("insert", id, text);

    public ValueTask ReplaceRangeAsync(string id, int start, int end, string text, bool selectReplacement) =>
        Module.InvokeVoidAsync("replaceRange", id, start, end, TextTransport.ToUtf16Bytes(text), selectReplacement);

    public ValueTask SelectRangeAsync(string id, int start, int end, bool focusEditor) =>
        Module.InvokeVoidAsync("selectRange", id, start, end, focusEditor);

    public ValueTask ClearHighlightAsync() => module?.InvokeVoidAsync("clearHighlight") ?? ValueTask.CompletedTask;

    public ValueTask<CommandResult> CommandAsync(string name) => Module.InvokeAsync<CommandResult>("command", name);

    public ValueTask FocusAsync() => module?.InvokeVoidAsync("focus") ?? ValueTask.CompletedTask;

    public ValueTask<bool> PrintAsync(string title) => Module.InvokeAsync<bool>("print", title);

    public ValueTask FlushAsync() => module?.InvokeVoidAsync("flush") ?? ValueTask.CompletedTask;

    public ValueTask PersistAllAsync() => Module.InvokeVoidAsync("persistAll");

    public ValueTask InitTabDragAsync(ElementReference tabList, object callbacks) =>
        Module.InvokeVoidAsync("initTabDrag", tabList, callbacks);

    public ValueTask ScrollTabIntoViewAsync(ElementReference tabList, string id) =>
        module?.InvokeVoidAsync("scrollTabIntoView", tabList, id) ?? ValueTask.CompletedTask;


    public ValueTask FocusElementAsync(ElementReference element) =>
        module?.InvokeVoidAsync("focusElement", element) ?? ValueTask.CompletedTask;

    public ValueTask<ElementRect?> GetRectAsync(ElementReference element) =>
        module?.InvokeAsync<ElementRect?>("elementRect", element) ?? ValueTask.FromResult<ElementRect?>(null);

    public ValueTask FitMenuAsync(ElementReference element) =>
        module?.InvokeVoidAsync("fitMenu", element) ?? ValueTask.CompletedTask;

    public async ValueTask<IJSObjectReference?> OpenDialogAsync(ElementReference element) =>
        module is null ? null : await module.InvokeAsync<IJSObjectReference>("openDialog", element);

    public void Invalidate(string? id = null)
    {
        if (id is null || id == cachedId)
        {
            cachedId = null;
            cachedText = null;
            cachedVersion = -1;
        }
    }

    public async ValueTask DisposeAsync()
    {
        cachedId = null;
        cachedText = null;
        cachedVersion = -1;
        if (module is null) return;
        try
        {
            await module.InvokeVoidAsync("dispose");
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        module = null;
    }
}
