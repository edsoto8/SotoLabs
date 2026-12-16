using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace SotoLabs.Notepad.Services;

/// <summary>A file chosen by the user (picker, drag and drop, recent list) but not yet read.</summary>
public sealed record PickedFile
{
    public string Token { get; init; } = "";
    public string Name { get; init; } = "";
    public long Size { get; init; }
    public long LastModified { get; init; }

    /// <summary>The browser supplied a writable handle, so Save can write back to this file.</summary>
    public bool HasHandle { get; init; }

    // Set when a save picker failed for a reason other than cancellation.
    public bool Ok { get; init; } = true;
    public string? Error { get; init; }
    public string? Message { get; init; }
}

public sealed record FileWriteResult
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public long LastModified { get; init; }
    public string? Name { get; init; }

    public bool PermissionDenied => Error is "NotAllowedError" or "SecurityError";
}

public sealed record FileReadResult
{
    public bool Ok { get; init; }
    public byte[]? Bytes { get; init; }
    public long LastModified { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
}

public sealed record FileInfoResult(long LastModified, long Size, string? Error);

public sealed record FileCapabilities(bool OpenPicker, bool SavePicker, bool DirectSave);

public sealed record RecentRemembered(string Id, bool HasHandle);

public sealed record RecentOpenResult
{
    public bool Ok { get; init; }
    public PickedFile? File { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
}

/// <summary>Typed wrapper around <c>js/notepad/files.js</c>.</summary>
public sealed class FileService(IJSRuntime js) : IAsyncDisposable
{
    /// <summary>Files larger than this are refused (see docs/notepad/performance.md).</summary>
    public const long MaxFileBytes = 20L * 1024 * 1024;

    /// <summary>Files larger than this open only after a warning.</summary>
    public const long LargeFileBytes = 5L * 1024 * 1024;

    private IJSObjectReference? module;
    private IJSObjectReference? dropTarget;

    public FileCapabilities Capabilities { get; private set; } = new(false, false, false);

    private IJSObjectReference Module => module ?? throw new InvalidOperationException("File service not initialized.");

    public async Task InitAsync(ElementReference dropElement, object callbacks)
    {
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/notepad/files.js");
        Capabilities = await module.InvokeAsync<FileCapabilities>("capabilities");
        dropTarget = await module.InvokeAsync<IJSObjectReference>("initDropTarget", dropElement, callbacks);
    }

    public async Task<IReadOnlyList<PickedFile>> PickFilesAsync() =>
        await Module.InvokeAsync<PickedFile[]>("pickFiles");

    public async Task<byte[]> ReadBytesAsync(string token) => await Module.InvokeAsync<byte[]>("readBytes", token);

    public ValueTask DiscardAsync(string token) => Module.InvokeVoidAsync("discard", token);

    public ValueTask<string?> FindOpenDocumentAsync(string token) => Module.InvokeAsync<string?>("findOpenDocument", token);

    public ValueTask<bool> AttachAsync(string token, string documentId, string session, bool persist) =>
        Module.InvokeAsync<bool>("attach", token, documentId, session, persist);

    public ValueTask DetachAsync(string documentId) => Module.InvokeVoidAsync("detach", documentId);

    public ValueTask<bool> HasSourceAsync(string documentId) => Module.InvokeAsync<bool>("hasSource", documentId);

    public ValueTask<bool> RestoreHandleAsync(string session, string documentId) =>
        Module.InvokeAsync<bool>("restoreHandle", session, documentId);

    public ValueTask PersistHandlesAsync(string session) => Module.InvokeVoidAsync("persistHandles", session);

    public ValueTask<FileReadResult> ReadSourceAsync(string documentId) => Module.InvokeAsync<FileReadResult>("readSource", documentId);

    public ValueTask<FileInfoResult?> GetFileInfoAsync(string documentId) => Module.InvokeAsync<FileInfoResult?>("getFileInfo", documentId);

    public ValueTask<FileWriteResult> WriteSourceAsync(string documentId, byte[] bytes) =>
        Module.InvokeAsync<FileWriteResult>("writeSource", documentId, bytes);

    public ValueTask<PickedFile?> PickSaveTargetAsync(string suggestedName) =>
        Module.InvokeAsync<PickedFile?>("pickSaveTarget", suggestedName);

    public ValueTask<FileWriteResult> WriteTokenAsync(string token, byte[] bytes) =>
        Module.InvokeAsync<FileWriteResult>("writeToken", token, bytes);

    public ValueTask<bool> DownloadAsync(string name, byte[] bytes) => Module.InvokeAsync<bool>("download", name, bytes);

    public ValueTask<RecentRemembered> RememberRecentAsync(string documentId, string name) =>
        Module.InvokeAsync<RecentRemembered>("rememberRecent", documentId, name);

    public ValueTask<RecentOpenResult> OpenRecentAsync(string id) => Module.InvokeAsync<RecentOpenResult>("openRecent", id);

    public ValueTask ForgetRecentAsync(string id) => Module.InvokeVoidAsync("forgetRecent", id);

    public ValueTask ClearRecentAsync() => Module.InvokeVoidAsync("clearRecent");

    public ValueTask<bool> OpenWindowAsync(string url, IEnumerable<string>? tokens = null) =>
        Module.InvokeAsync<bool>("openWindow", url, tokens?.ToArray() ?? []);

    public async Task<IReadOnlyList<PickedFile>> TakeTransferAsync(string windowKey) =>
        await Module.InvokeAsync<PickedFile[]>("takeTransfer", windowKey);

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (dropTarget is not null)
            {
                await dropTarget.InvokeVoidAsync("dispose");
                await dropTarget.DisposeAsync();
            }

            if (module is not null)
            {
                await module.InvokeVoidAsync("reset");
                await module.DisposeAsync();
            }
        }
        catch (JSDisconnectedException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        dropTarget = null;
        module = null;
    }
}
