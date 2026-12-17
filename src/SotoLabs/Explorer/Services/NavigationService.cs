using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

public enum NavigationKind
{
    /// <summary>Normal navigation: the current location goes on the back stack.</summary>
    Push,

    /// <summary>Replace the current location without touching history (restore, refresh).</summary>
    Replace,
}

/// <summary>
/// Loads folders into panes. Listings are cached (bounded LRU) so going back, forward or up is
/// instant; a cached listing older than <see cref="FreshFor"/> is shown at once and re-read in the
/// background (stale-while-revalidate). Sizes and dates are loaded after the names, in chunks,
/// so a large folder appears immediately.
/// </summary>
public sealed class NavigationService(IReadOnlyFileSystem fs)
{
    /// <summary>Parent path used for the pseudo-entries of the "Locations" start view.</summary>
    public const string LocationsParent = "\u0001locations";

    public const int MaxCachedListings = 64;
    public const int MetadataChunk = 400;

    private readonly Dictionary<string, DirectoryListing> cache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> lru = new();
    private readonly Dictionary<PaneState, CancellationTokenSource> loads = new(ReferenceEqualityComparer.Instance);

    public TimeSpan FreshFor { get; set; } = TimeSpan.FromSeconds(3);

    public bool ShowHidden { get; set; } = true;

    /// <summary>Supplies "Location" column text for sorting; set by the page.</summary>
    public Func<FileEntry, string>? LocationOf { get; set; }

    /// <summary>Supplies the entries of the start view (one per mounted location).</summary>
    public Func<IEnumerable<FileEntry>>? LocationEntries { get; set; }

    /// <summary>Raised when a pane's items, metadata or loading state change.</summary>
    public event Action<PaneState>? PaneChanged;

    public IReadOnlyFileSystem FileSystem => fs;

    private static string Key(string rootId, string path) => rootId + "\0" + path;

    // ---- navigation ------------------------------------------------------------------------

    public async Task<bool> NavigateAsync(PaneState pane, PaneLocation target, NavigationKind kind = NavigationKind.Push,
        string? focusName = null, double scrollTop = 0)
    {
        if (kind == NavigationKind.Push && !pane.Location.IsEmpty && pane.Location != target) pane.History.Push(pane.Snapshot());
        return await ShowAsync(pane, target, focusName, scrollTop);
    }

    public async Task<bool> BackAsync(PaneState pane)
    {
        var entry = pane.History.Back(pane.Snapshot());
        if (entry is null) return false;
        await ShowAsync(pane, entry.Location, entry.SelectedName, entry.ScrollTop);
        return true;
    }

    public async Task<bool> ForwardAsync(PaneState pane)
    {
        var entry = pane.History.Forward(pane.Snapshot());
        if (entry is null) return false;
        await ShowAsync(pane, entry.Location, entry.SelectedName, entry.ScrollTop);
        return true;
    }

    /// <summary>Parent folder, focusing the folder we came from. From a location's root, goes to the Locations view.</summary>
    public async Task<bool> UpAsync(PaneState pane)
    {
        var loc = pane.Location;
        if (loc.IsEmpty) return false;
        if (loc.IsSearch)
        {
            if (loc.RootId.Length == 0) return await NavigateAsync(pane, PaneLocation.None);
            return await NavigateAsync(pane, PaneLocation.Folder(loc.RootId, loc.Path));
        }

        if (loc.Path.Length == 0)
        {
            var ok = await NavigateAsync(pane, PaneLocation.None);
            FocusLocation(pane, loc.RootId);
            PaneChanged?.Invoke(pane);
            return ok;
        }

        return await NavigateAsync(pane, PaneLocation.Folder(loc.RootId, EntryPath.Parent(loc.Path)), focusName: EntryPath.Name(loc.Path));
    }

    private static void FocusLocation(PaneState pane, string rootId)
    {
        var i = pane.View.ToList().FindIndex(e => e.RootId == rootId && e.ParentPath == LocationsParent);
        if (i >= 0) pane.MoveTo(i, extend: false);
    }

    /// <summary>Re-reads the pane's folder from disk (F5), keeping selection.</summary>
    public async Task RefreshAsync(PaneState pane)
    {
        if (pane.Location.IsSearch || pane.Location.IsEmpty)
        {
            await ShowAsync(pane, pane.Location, pane.Current?.Name, pane.ScrollTop);
            return;
        }

        Invalidate(pane.Location.RootId, pane.Location.Path, recursive: false);
        await ShowAsync(pane, pane.Location, pane.Current?.Name, pane.ScrollTop);
    }

    private async Task<bool> ShowAsync(PaneState pane, PaneLocation target, string? focusName, double scrollTop)
    {
        Cancel(pane);
        pane.Location = target;
        pane.ScrollTop = scrollTop;
        pane.Error = null;
        pane.ErrorKind = FsErrorKind.None;
        pane.Search = target.IsSearch ? pane.Search : null;
        if (pane.Sort.Column == SortColumn.Relevance && !target.IsSearch) pane.Sort = pane.Sort with { Column = SortColumn.Name };

        if (target.IsEmpty)
        {
            pane.Listing = null;
            pane.Loading = false;
            pane.SetItems(LocationEntries?.Invoke() ?? [], showHidden: true, focusName);
            PaneChanged?.Invoke(pane);
            return true;
        }

        if (target.IsSearch)
        {
            // Results are supplied by the search service; the pane only changes location here.
            pane.Listing = null;
            if (pane.Search is null) pane.Clear();
            PaneChanged?.Invoke(pane);
            return true;
        }

        var cts = new CancellationTokenSource();
        loads[pane] = cts;
        var token = cts.Token;

        var key = Key(target.RootId, target.Path);
        if (cache.TryGetValue(key, out var cached))
        {
            Touch(key);
            Apply(pane, cached, focusName);
            var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - cached.ReadAt;
            if (age > FreshFor.TotalMilliseconds) _ = RevalidateAsync(pane, target, token);
            else if (!cached.MetadataComplete) _ = LoadMetadataAsync(pane, cached, token);
            return true;
        }

        pane.Listing = null;
        pane.Loading = true;
        pane.Clear();
        PaneChanged?.Invoke(pane);

        DirectoryListing listing;
        try
        {
            listing = await fs.ListAsync(target.RootId, target.Path, token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        if (token.IsCancellationRequested) return false;
        pane.Loading = false;
        if (!listing.Ok)
        {
            pane.Error = listing.Message ?? listing.Error.ToString();
            pane.ErrorKind = listing.Error;
            pane.Clear();
            PaneChanged?.Invoke(pane);
            return false;
        }

        Store(listing);
        Apply(pane, listing, focusName);
        _ = LoadMetadataAsync(pane, listing, token);
        return true;
    }

    private void Apply(PaneState pane, DirectoryListing listing, string? focusName)
    {
        pane.Listing = listing;
        pane.Loading = false;
        pane.SetItems(listing.Entries, ShowHidden, focusName);
        pane.Rebuild(ShowHidden, focusName, LocationOf);
        PaneChanged?.Invoke(pane);
    }

    private async Task RevalidateAsync(PaneState pane, PaneLocation target, CancellationToken token)
    {
        DirectoryListing fresh;
        try
        {
            fresh = await fs.ListAsync(target.RootId, target.Path, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested || pane.Location != target) return;
        if (!fresh.Ok)
        {
            // The folder disappeared or access was revoked since it was cached.
            Invalidate(target.RootId, target.Path, recursive: true);
            pane.Error = fresh.Message ?? fresh.Error.ToString();
            pane.ErrorKind = fresh.Error;
            pane.Listing = null;
            pane.Clear();
            PaneChanged?.Invoke(pane);
            return;
        }

        // Keep known metadata so sizes don't blink while the fresh values load.
        if (cache.TryGetValue(Key(target.RootId, target.Path), out var old))
        {
            var known = old.Entries.Where(e => !e.IsDirectory).ToDictionary(e => e.Name, StringComparer.Ordinal);
            foreach (var e in fresh.Entries)
            {
                if (e.IsDirectory || !known.TryGetValue(e.Name, out var k)) continue;
                e.Size = k.Size;
                e.ModifiedMs = k.ModifiedMs;
            }
        }

        Store(fresh);
        var focus = pane.Current?.Name;
        pane.Listing = fresh;
        pane.SetItems(fresh.Entries, ShowHidden, focus);
        pane.Rebuild(ShowHidden, focus, LocationOf);
        PaneChanged?.Invoke(pane);
        await LoadMetadataAsync(pane, fresh, token);
    }

    private async Task LoadMetadataAsync(PaneState pane, DirectoryListing listing, CancellationToken token)
    {
        var count = listing.Entries.Count;
        for (var start = 0; start < count; start += MetadataChunk)
        {
            if (token.IsCancellationRequested) return;
            bool ok;
            try
            {
                ok = await fs.LoadMetadataAsync(listing, start, MetadataChunk, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Microsoft.JSInterop.JSException)
            {
                return;
            }

            if (!ok || token.IsCancellationRequested) return;
            if (pane.Listing == listing)
            {
                // Size/date sorts and filters depend on metadata; re-apply them as it arrives.
                if (pane.Sort.Column is SortColumn.Size or SortColumn.Modified || pane.Filter?.NeedsMetadata == true)
                {
                    pane.Rebuild(ShowHidden, locationOf: LocationOf);
                }
                else
                {
                    pane.Touch();
                }

                PaneChanged?.Invoke(pane);
            }
        }

        listing.MetadataComplete = true;
    }

    public void Cancel(PaneState pane)
    {
        if (loads.Remove(pane, out var cts))
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    // ---- shared listings (tree, column view, autocomplete) ---------------------------------

    /// <summary>A listing from the cache, or read now. Used by the tree, column view and address autocomplete.</summary>
    public async Task<DirectoryListing> GetListingAsync(string rootId, string path, bool allowStale = true, CancellationToken token = default)
    {
        var key = Key(rootId, path);
        if (cache.TryGetValue(key, out var cached))
        {
            var age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - cached.ReadAt;
            if (allowStale || age <= FreshFor.TotalMilliseconds)
            {
                Touch(key);
                return cached;
            }
        }

        var listing = await fs.ListAsync(rootId, path, token);
        if (listing.Ok) Store(listing);
        return listing;
    }

    public DirectoryListing? Peek(string rootId, string path) => cache.GetValueOrDefault(Key(rootId, path));

    /// <summary>Loads remaining metadata of a cached listing (column view).</summary>
    public async Task EnsureMetadataAsync(DirectoryListing listing, CancellationToken token = default)
    {
        for (var start = 0; !listing.MetadataComplete && start < listing.Entries.Count; start += MetadataChunk)
        {
            if (!await fs.LoadMetadataAsync(listing, start, MetadataChunk, token)) return;
        }

        listing.MetadataComplete = true;
    }

    public void Invalidate(string rootId, string? path = null, bool recursive = true)
    {
        var prefix = rootId + "\0";
        foreach (var key in cache.Keys.ToList())
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var p = key[prefix.Length..];
            var match = path is null || p == path || (recursive && EntryPath.IsWithin(p, path));
            if (!match) continue;
            cache.Remove(key);
            lru.Remove(key);
        }
    }

    public void InvalidateAll()
    {
        cache.Clear();
        lru.Clear();
    }

    public int CachedListings => cache.Count;

    /// <summary>Folder listings read this session (used by Quick Open for unindexed locations).</summary>
    public IEnumerable<DirectoryListing> Listings => cache.Values;

    private void Store(DirectoryListing listing)
    {
        var key = Key(listing.RootId, listing.Path);
        cache[key] = listing;
        Touch(key);
        while (lru.Count > MaxCachedListings)
        {
            var oldest = lru.Last!.Value;
            lru.RemoveLast();
            cache.Remove(oldest);
        }
    }

    private void Touch(string key)
    {
        lru.Remove(key);
        lru.AddFirst(key);
    }
}
