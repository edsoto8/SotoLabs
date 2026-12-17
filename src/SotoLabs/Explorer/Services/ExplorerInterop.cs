using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SotoLabs.Explorer.Services;

public sealed record KeysInit(bool IsMac, bool DarkSystem);

public sealed record RegionInfo(string Name, int Pane);

/// <summary>Typed wrapper around <c>js/explorer/keys.js</c> (keyboard dispatch, focus, clipboard, scrolling, resizers).</summary>
public sealed class ExplorerInterop(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? module;
    private readonly List<IJSObjectReference> handles = [];

    public bool Ready => module is not null;

    private IJSObjectReference Module => module ?? throw new InvalidOperationException("Explorer interop not initialized.");

    public async Task<KeysInit> InitAsync(ElementReference root, object callbacks)
    {
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/explorer/keys.js");
        return await module.InvokeAsync<KeysInit>("init", root, callbacks);
    }

    public ValueTask SetBindingsAsync(IEnumerable<KeyBinding> bindings) =>
        Module.InvokeVoidAsync("setBindings", bindings.Select(b => new { combo = b.Combo, command = b.Command, context = b.Context, allowInInputs = b.AllowInInputs, focusesInput = b.FocusesInput }).ToArray() as object);

    public ValueTask<bool> FocusRegionAsync(string region, int pane = -1) => Module.InvokeAsync<bool>("focusRegion", region, pane);

    public ValueTask<RegionInfo?> CycleRegionAsync(int direction) => Module.InvokeAsync<RegionInfo?>("cycleRegion", direction);

    public ValueTask<RegionInfo> ActiveRegionAsync() => Module.InvokeAsync<RegionInfo>("activeRegion");

    public ValueTask SaveFocusAsync() => Module.InvokeVoidAsync("saveFocus");

    public ValueTask<bool> RestoreFocusAsync() => Module.InvokeAsync<bool>("restoreFocus");

    public ValueTask FocusElementAsync(ElementReference element, bool select = false) => Module.InvokeVoidAsync("focusElement", element, select);

    public ValueTask<bool> FocusSelectorAsync(string selector) => Module.InvokeAsync<bool>("focusSelector", selector);

    public ValueTask<double> EnsureRowVisibleAsync(ElementReference container, int index, double rowHeight, double headerHeight) =>
        Module.InvokeAsync<double>("ensureRowVisible", container, index, rowHeight, headerHeight);

    public ValueTask<int> PageRowsAsync(ElementReference container, double rowHeight, double headerHeight) =>
        Module.InvokeAsync<int>("pageRows", container, rowHeight, headerHeight);

    public ValueTask<double> GetScrollTopAsync(ElementReference container) => Module.InvokeAsync<double>("getScrollTop", container);

    public ValueTask SetScrollTopAsync(ElementReference container, double value) => Module.InvokeVoidAsync("setScrollTop", container, value);

    public ValueTask ScrollIntoViewAsync(string selector) => Module.InvokeVoidAsync("scrollIntoView", selector);

    public ValueTask ScrollToEndAsync(ElementReference element) => Module.InvokeVoidAsync("scrollToEnd", element);

    public ValueTask<double> ElementWidthAsync(ElementReference element) => Module.InvokeAsync<double>("elementWidth", element);

    public async Task ObserveWidthAsync(ElementReference element, object callbacks, string method)
    {
        var handle = await Module.InvokeAsync<IJSObjectReference?>("observeWidth", element, callbacks, method);
        if (handle is not null) handles.Add(handle);
    }

    public async Task InitResizerAsync(ElementReference handle, object callbacks, string method, string id, bool invert)
    {
        var h = await Module.InvokeAsync<IJSObjectReference?>("initResizer", handle, callbacks, method, id, null, invert);
        if (h is not null) handles.Add(h);
    }

    public async Task InitColumnResizeAsync(ElementReference header, object callbacks)
    {
        var h = await Module.InvokeAsync<IJSObjectReference?>("initColumnResize", header, callbacks);
        if (h is not null) handles.Add(h);
    }

    /// <summary>Prevents browser defaults for keys a combobox input handles itself. Dispose the result when the input goes away.</summary>
    public async Task<IJSObjectReference?> GuardKeysAsync(ElementReference element) =>
        await Module.InvokeAsync<IJSObjectReference?>("guardKeys", element);

    public ValueTask<bool> CopyTextAsync(string text) => Module.InvokeAsync<bool>("copyText", text);

    public ValueTask<bool> ToggleFullscreenAsync(ElementReference element) => Module.InvokeAsync<bool>("toggleFullscreen", element);

    public ValueTask<bool> OpenInNotepadAsync(IJSObjectReference file) => Module.InvokeAsync<bool>("openInNotepad", file);

    public async ValueTask DisposeAsync()
    {
        try
        {
            foreach (var h in handles)
            {
                await h.InvokeVoidAsync("dispose");
                await h.DisposeAsync();
            }

            if (module is not null)
            {
                await module.InvokeVoidAsync("dispose");
                await module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        handles.Clear();
        module = null;
    }
}
