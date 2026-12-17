using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>Browser capabilities found by feature detection (never by browser name).</summary>
public sealed record BrowserCapabilities
{
    public bool DirectoryPicker { get; init; }
    public bool PersistentHandles { get; init; }
    public bool DirectoryInput { get; init; }
    public bool DragAndDropHandles { get; init; }
    public bool Clipboard { get; init; }
    public bool IndexedDb { get; init; }
    public bool SecureContext { get; init; }
    public bool PdfViewer { get; init; }
    public bool PdfViewerKnown { get; init; }
    public bool Fullscreen { get; init; }
    public bool KeyboardLock { get; init; }
    public bool HighlightApi { get; init; }
    public bool StorageEstimate { get; init; }
    public bool PersistentStorage { get; init; }
    public bool IsMac { get; init; }
    /// <summary>The page is inside a frame of another origin (e.g. VS Code's Simple Browser), where file pickers are blocked.</summary>
    public bool EmbeddedFrame { get; init; }
    public string UserAgent { get; init; } = "";
}

public sealed record PickResult(string Status, MountInfo? Mount, bool Existing, bool Persisted, string? Message)
{
    public bool Ok => Status == "ok" && Mount is not null;
}

public sealed record RestoreResult(bool Ok, string? Message, MountInfo[] Mounts);

/// <summary>
/// <see cref="IReadOnlyFileSystem"/> over <c>js/explorer/fs.js</c> (File System Access API, with
/// a webkitdirectory snapshot fallback). Also exposes mount management, which only the browser
/// can do. Handles never leave JavaScript.
/// </summary>
public sealed class BrowserFileSystemService(IJSRuntime js) : IReadOnlyFileSystem, IAsyncDisposable
{
    private IJSObjectReference? module;
    private IJSObjectReference? dropTarget;

    public BrowserCapabilities Capabilities { get; private set; } = new();

    private IJSObjectReference Module => module ?? throw new InvalidOperationException("File system not initialized.");

    public async Task InitAsync()
    {
        module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/explorer/fs.js");
        Capabilities = await module.InvokeAsync<BrowserCapabilities>("capabilities");
    }

    public async Task InitDropTargetAsync(ElementReference element, object callbacks) =>
        dropTarget = await Module.InvokeAsync<IJSObjectReference>("initDropTarget", element, callbacks);

    // ---- mounts ----------------------------------------------------------------------------

    public async Task<PickResult> PickDirectoryAsync() => ToPick(await Module.InvokeAsync<PickDto>("pickDirectory"));

    public async Task<PickResult> PickSnapshotAsync() => ToPick(await Module.InvokeAsync<PickDto>("pickSnapshot"));

    public async Task<PickResult> RelocateAsync(string id) => ToPick(await Module.InvokeAsync<PickDto>("relocate", id));

    public async Task<RestoreResult> RestoreMountsAsync()
    {
        var dto = await Module.InvokeAsync<RestoreDto>("restoreMounts");
        return new RestoreResult(dto.Ok, dto.Message, dto.Mounts ?? []);
    }

    /// <summary>Asks the browser for read access again. Must run during a click or key press.</summary>
    public async Task<MountStatus> RequestPermissionAsync(string id) =>
        await Module.InvokeAsync<string>("requestPermission", id) switch
        {
            "granted" => MountStatus.Connected,
            "prompt" => MountStatus.NeedsPermission,
            "unavailable" => MountStatus.Unavailable,
            _ => MountStatus.Denied,
        };

    public async Task<MountStatus> CheckMountAsync(string id) =>
        await Module.InvokeAsync<string>("checkMount", id) switch
        {
            "connected" => MountStatus.Connected,
            "needsPermission" => MountStatus.NeedsPermission,
            "denied" => MountStatus.Denied,
            _ => MountStatus.Unavailable,
        };

    public ValueTask RemoveMountAsync(string id) => Module.InvokeVoidAsync("removeMount", id);

    public ValueTask SetLabelAsync(string id, string? label) => Module.InvokeVoidAsync("setLabel", id, label);

    public ValueTask InvalidateAsync(string? rootId = null, string? path = null) => Module.InvokeVoidAsync("invalidate", rootId, path);

    public ValueTask ForgetAllAsync() => Module.InvokeVoidAsync("forgetAll");

    /// <summary>A copy of the file as a JS File (no handle) for handing to Notepad.</summary>
    public ValueTask<IJSObjectReference> FileForTransferAsync(string rootId, string path) =>
        Module.InvokeAsync<IJSObjectReference>("fileForTransfer", rootId, path);

    private static PickResult ToPick(PickDto dto) => new(dto.Status ?? "error", dto.Mount, dto.Existing, dto.Persisted, dto.Message);

    // ---- IReadOnlyFileSystem ---------------------------------------------------------------

    public async Task<DirectoryListing> ListAsync(string rootId, string path, CancellationToken cancellationToken = default)
    {
        var dto = await Module.InvokeAsync<ListDto>("list", cancellationToken, rootId, path);
        if (!dto.Ok) return DirectoryListing.Failure(rootId, path, ParseError(dto.Error), dto.Message);
        return new DirectoryListing
        {
            RootId = rootId,
            Path = path,
            Ok = true,
            Token = dto.Token,
            ReadAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Entries = PackedEntries.FromListing(rootId, path, dto.Names ?? "", dto.Kinds ?? ""),
        };
    }

    public async Task<bool> LoadMetadataAsync(DirectoryListing listing, int start, int count, CancellationToken cancellationToken = default)
    {
        if (listing.Token is null) return false;
        var bytes = await Module.InvokeAsync<byte[]?>("statListing", cancellationToken, listing.Token, start, count);
        if (bytes is null) return false;
        var values = PackedEntries.Doubles(bytes);
        // Entries were filtered for invalid names only, which never happens with real handles; guard anyway.
        for (var i = 0; i < count && start + i < listing.Entries.Count && i * 2 + 1 < values.Length; i++)
        {
            var entry = listing.Entries[start + i];
            if (!entry.IsDirectory) PackedEntries.Apply(entry, values[i * 2], values[i * 2 + 1]);
        }

        if (start + count >= listing.Entries.Count) listing.MetadataComplete = true;
        return true;
    }

    public async Task<FileEntry?> StatAsync(string rootId, string path, CancellationToken cancellationToken = default)
    {
        var dto = await Module.InvokeAsync<StatDto>("stat", cancellationToken, rootId, path);
        if (!dto.Ok) return null;
        var entry = new FileEntry(rootId, EntryPath.Parent(path), path.Length == 0 ? dto.Name ?? "" : EntryPath.Name(path), dto.Kind == "d");
        if (!entry.IsDirectory)
        {
            entry.Size = (long)dto.Size;
            entry.ModifiedMs = (long)dto.Modified;
        }

        return entry;
    }

    public async IAsyncEnumerable<WalkBatch> WalkAsync(string rootId, string path, WalkOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var walkId = await Module.InvokeAsync<string>("walkStart", rootId, path, new
        {
            exclusions = options.Exclusions.ToArray(),
            includeMetadata = options.IncludeMetadata,
            batchSize = options.BatchSize,
            concurrency = options.Concurrency,
            maxEntries = options.MaxEntries,
        });
        var finished = false;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var dto = await Module.InvokeAsync<WalkDto>("walkNext", walkId);
                var batch = new WalkBatch
                {
                    Entries = PackedEntries.FromWalk(rootId, dto.Names ?? "", dto.Kinds ?? "", dto.Meta),
                    DirectoriesVisited = dto.Dirs,
                    ErrorCount = dto.Errors,
                    ErrorPaths = dto.ErrorPaths ?? [],
                    Excluded = dto.Excluded,
                    EmptyDirectories = dto.EmptyDirs ?? [],
                    Done = dto.Done,
                    Truncated = dto.Truncated,
                };
                if (batch.Done) finished = true;
                yield return batch;
                if (finished) yield break;
            }
        }
        finally
        {
            if (!finished && module is not null)
            {
                try
                {
                    await module.InvokeVoidAsync("walkCancel", walkId);
                }
                catch (JSDisconnectedException)
                {
                }
            }
        }
    }

    public async Task<TextReadResult> ReadTextAsync(string rootId, string path, long maxBytes, CancellationToken cancellationToken = default) =>
        ToText(await Module.InvokeAsync<TextDto>("readText", cancellationToken, rootId, path, maxBytes));

    public async Task<IReadOnlyList<TextReadResult>> ReadTextBatchAsync(string rootId, IReadOnlyList<string> paths, long maxBytes,
        CancellationToken cancellationToken = default)
    {
        var dtos = await Module.InvokeAsync<TextDto[]>("readTextBatch", cancellationToken, rootId, paths, maxBytes);
        return dtos.Select(ToText).ToList();
    }

    public async Task<ObjectUrlResult> CreateObjectUrlAsync(string rootId, string path, string owner)
    {
        var dto = await Module.InvokeAsync<UrlDto>("objectUrl", rootId, path, owner);
        return new ObjectUrlResult
        {
            Ok = dto.Ok,
            Url = dto.Url,
            MimeType = dto.MimeType,
            Size = (long)dto.Size,
            ModifiedMs = (long)dto.Modified,
            Error = ParseError(dto.Error),
            Message = dto.Message,
        };
    }

    public async Task ReleaseObjectUrlsAsync(string owner)
    {
        if (module is null) return;
        await module.InvokeVoidAsync("releaseUrls", owner);
    }

    public async Task<bool> DownloadAsync(string rootId, string path) => await Module.InvokeAsync<bool>("download", rootId, path);

    public async Task ReleaseListingAsync(string? token)
    {
        if (token is null || module is null) return;
        await module.InvokeVoidAsync("releaseListing", token);
    }

    private static TextReadResult ToText(TextDto dto) => new()
    {
        Ok = dto.Ok,
        Error = ParseError(dto.Error),
        Message = dto.Message,
        Text = dto.Text ?? "",
        Size = (long)dto.Size,
        ModifiedMs = (long)dto.Modified,
        Truncated = dto.Truncated,
        Binary = dto.Binary,
        Encoding = dto.Encoding ?? "UTF-8",
    };

    public static FsErrorKind ParseError(string? error) =>
        Enum.TryParse<FsErrorKind>(error, out var kind) ? kind : error is null ? FsErrorKind.None : FsErrorKind.Other;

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

        dropTarget = null;
        module = null;
    }

    // ---- DTOs ------------------------------------------------------------------------------

    private sealed record PickDto(string? Status, MountInfo? Mount, bool Existing, bool Persisted, string? Error, string? Message);

    private sealed record RestoreDto(bool Ok, string? Message, MountInfo[]? Mounts);

    private sealed record ListDto(bool Ok, string? Error, string? Message, string? Token, string? Names, string? Kinds);

    private sealed record StatDto(bool Ok, string? Error, string? Message, string? Kind, string? Name, double Size, double Modified);

    private sealed record WalkDto(string? Names, string? Kinds, byte[]? Meta, int Dirs, int Errors, string[]? ErrorPaths, int Excluded,
        string[]? EmptyDirs, bool Done, bool Truncated);

    private sealed record TextDto(bool Ok, string? Error, string? Message, string? Text, double Size, double Modified, bool Truncated,
        bool Binary, string? Encoding);

    private sealed record UrlDto(bool Ok, string? Url, string? MimeType, double Size, double Modified, string? Error, string? Message);
}
