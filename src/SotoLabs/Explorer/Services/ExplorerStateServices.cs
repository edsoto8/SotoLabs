using SotoLabs.Explorer.Models;

namespace SotoLabs.Explorer.Services;

/// <summary>Preferences in localStorage ("sotolabs.explorer.settings").</summary>
public sealed class ExplorerSettingsService(IKeyValueStore store)
{
    public const string Key = "sotolabs.explorer.settings";

    public ExplorerSettings Current { get; private set; } = new();

    public bool CanPersist { get; private set; } = true;

    public event Action? Changed;

    public async Task LoadAsync()
    {
        Current = Parse(await store.GetPreferenceAsync(Key));
    }

    public static ExplorerSettings Parse(string? json) => (ExplorerJson.Deserialize<ExplorerSettings>(json) ?? new ExplorerSettings()).Normalize();

    public async Task UpdateAsync(Action<ExplorerSettings> change)
    {
        var next = Current.Clone();
        change(next);
        Current = next.Normalize();
        CanPersist = await store.SetPreferenceAsync(Key, ExplorerJson.Serialize(Current));
        Changed?.Invoke();
    }

    public async Task ResetAsync()
    {
        Current = new ExplorerSettings().Normalize();
        await store.DeletePreferenceAsync(Key);
        Changed?.Invoke();
    }
}

/// <summary>
/// Favorites, bookmarks and saved searches, stored as one JSON document. Removing a bookmark
/// removes only the bookmark — never the file or folder it points to.
/// </summary>
public sealed class BookmarkService(IKeyValueStore store)
{
    public const string Key = "bookmarks";
    public const int MaxPinned = 9;

    private List<Bookmark> items = [];

    public IReadOnlyList<Bookmark> All => items;

    /// <summary>Pinned bookmarks in order: the first nine get Alt+1…9.</summary>
    public IReadOnlyList<Bookmark> Pinned => items.Where(b => b.Pinned).OrderBy(b => b.Order).ToList();

    public event Action? Changed;

    public bool LastSaveFailed { get; private set; }

    public Func<long> Clock { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public async Task LoadAsync()
    {
        items = ExplorerJson.Deserialize<List<Bookmark>>(await store.GetAsync(Key)) ?? [];
        items.RemoveAll(b => b is null || string.IsNullOrEmpty(b.Id) || (b.Type != BookmarkType.Search && string.IsNullOrEmpty(b.RootId)));
        foreach (var b in items)
        {
            if (b.Type != BookmarkType.Search) b.Path = EntryPath.Normalize(b.Path) ?? "";
        }

        Renumber();
    }

    public Bookmark? Find(string id) => items.FirstOrDefault(b => b.Id == id);

    public Bookmark? FindLocation(string rootId, string path, BookmarkType? type = null) =>
        items.FirstOrDefault(b => b.Type != BookmarkType.Search && b.RootId == rootId && b.Path == path && (type is null || b.Type == type));

    public IEnumerable<string> Categories => items.Select(b => b.Category ?? "").Distinct();

    /// <summary>Adds a bookmark (or returns the existing one for the same location).</summary>
    public async Task<Bookmark> AddAsync(Bookmark bookmark)
    {
        if (bookmark.Type != BookmarkType.Search && FindLocation(bookmark.RootId, bookmark.Path, bookmark.Type) is { } existing) return existing;
        bookmark.CreatedAt = bookmark.CreatedAt == 0 ? Clock() : bookmark.CreatedAt;
        bookmark.Order = items.Count == 0 ? 0 : items.Max(b => b.Order) + 1;
        if (bookmark.Pinned && items.Count(b => b.Pinned) >= MaxPinned) bookmark.Pinned = false;
        items.Add(bookmark);
        await SaveAsync();
        return bookmark;
    }

    public async Task UpdateAsync(Bookmark bookmark)
    {
        var i = items.FindIndex(b => b.Id == bookmark.Id);
        if (i < 0) return;
        items[i] = bookmark;
        Renumber();
        await SaveAsync();
    }

    public async Task RemoveAsync(string id)
    {
        if (items.RemoveAll(b => b.Id == id) == 0) return;
        Renumber();
        await SaveAsync();
    }

    /// <summary>Moves a bookmark up (-1) or down (+1) among bookmarks of the same group (pinned list or category).</summary>
    public async Task MoveAsync(string id, int delta)
    {
        var bookmark = Find(id);
        if (bookmark is null) return;
        var group = items.Where(b => SameGroup(b, bookmark)).OrderBy(b => b.Order).ToList();
        var index = group.IndexOf(bookmark);
        var target = Math.Clamp(index + delta, 0, group.Count - 1);
        if (target == index) return;
        (group[index].Order, group[target].Order) = (group[target].Order, group[index].Order);
        Renumber();
        await SaveAsync();
    }

    private static bool SameGroup(Bookmark a, Bookmark b) =>
        a.Pinned == b.Pinned && (a.Pinned || string.Equals(a.Category ?? "", b.Category ?? "", StringComparison.OrdinalIgnoreCase));

    public async Task<bool> SetPinnedAsync(string id, bool pinned)
    {
        var bookmark = Find(id);
        if (bookmark is null) return false;
        if (pinned && !bookmark.Pinned && items.Count(b => b.Pinned) >= MaxPinned) return false;
        bookmark.Pinned = pinned;
        bookmark.Order = items.Max(b => b.Order) + 1;
        Renumber();
        await SaveAsync();
        return true;
    }

    public async Task MarkAccessedAsync(string id)
    {
        var bookmark = Find(id);
        if (bookmark is null) return;
        bookmark.AccessCount++;
        bookmark.LastAccessedAt = Clock();
        await SaveAsync(notify: false);
    }

    /// <summary>Points bookmarks of a location that was re-picked under a new id (repair).</summary>
    public async Task RetargetRootAsync(string oldRootId, string newRootId)
    {
        var changed = false;
        foreach (var b in items.Where(b => b.RootId == oldRootId))
        {
            b.RootId = newRootId;
            changed = true;
        }

        if (changed) await SaveAsync();
    }

    public async Task ClearAsync()
    {
        items.Clear();
        await store.DeleteAsync(Key);
        Changed?.Invoke();
    }

    public IReadOnlyList<Bookmark> Search(string query)
    {
        var tokens = FuzzyMatcher.Tokenize(query);
        if (tokens.Length == 0) return items.OrderBy(b => b.Order).ToList();
        return items.Select(b => (b, s: FuzzyMatcher.ScoreAll(tokens, b.Name + " " + (b.Category ?? "") + " " + b.Path,
                (b.Name + " " + (b.Category ?? "") + " " + b.Path).ToLowerInvariant(), true)))
            .Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.b).ToList();
    }

    private void Renumber()
    {
        var order = 0;
        foreach (var b in items.OrderBy(b => b.Order)) b.Order = order++;
    }

    private async Task SaveAsync(bool notify = true)
    {
        LastSaveFailed = !await store.SetAsync(Key, ExplorerJson.Serialize(items));
        if (notify) Changed?.Invoke();
    }
}

/// <summary>A visited folder, previewed file or executed search, as remembered by File Explorer itself.</summary>
public sealed class HistoryItem
{
    public string RootId { get; set; } = "";
    public string Path { get; set; } = "";
    public bool IsDirectory { get; set; }
    public long At { get; set; }
    public int Count { get; set; }
}

public sealed class SearchHistoryItem
{
    public string Query { get; set; } = "";
    public SearchScope Scope { get; set; }
    public bool Content { get; set; }
    public long At { get; set; }
}

public sealed class HistoryData
{
    public List<HistoryItem> Folders { get; set; } = [];
    public List<HistoryItem> Files { get; set; } = [];
    public List<SearchHistoryItem> Searches { get; set; } = [];

    /// <summary>Command id → (uses, last used).</summary>
    public Dictionary<string, HistoryItem> Commands { get; set; } = [];
}

/// <summary>
/// Local history of what was done inside File Explorer (not of files opened elsewhere). Can be
/// disabled and cleared in Settings → Privacy.
/// </summary>
public sealed class HistoryService(IKeyValueStore store)
{
    public const string Key = "history";
    public const int MaxFolders = 200;
    public const int MaxFiles = 100;
    public const int MaxSearches = 30;

    private HistoryData data = new();
    private bool dirty;
    private CancellationTokenSource? pendingSave;

    public bool Enabled { get; set; } = true;

    public Func<long> Clock { get; set; } = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>0 in tests: save immediately.</summary>
    public int SaveDelayMs { get; set; } = 800;

    public event Action? Changed;

    public async Task LoadAsync()
    {
        data = ExplorerJson.Deserialize<HistoryData>(await store.GetAsync(Key)) ?? new HistoryData();
    }

    public IReadOnlyList<HistoryItem> RecentFolders => data.Folders.OrderByDescending(f => f.At).ToList();

    public IReadOnlyList<HistoryItem> FrequentFolders => data.Folders.Where(f => f.Count > 1).OrderByDescending(f => f.Count).ThenByDescending(f => f.At).ToList();

    public IReadOnlyList<HistoryItem> RecentFiles => data.Files.OrderByDescending(f => f.At).ToList();

    public IReadOnlyList<SearchHistoryItem> RecentSearches => data.Searches.OrderByDescending(s => s.At).ToList();

    public int CommandUses(string id) => data.Commands.TryGetValue(id, out var c) ? c.Count : 0;

    public long CommandLastUsed(string id) => data.Commands.TryGetValue(id, out var c) ? c.At : 0;

    public void VisitFolder(string rootId, string path) => Record(data.Folders, rootId, path, true, MaxFolders);

    public void PreviewFile(string rootId, string path) => Record(data.Files, rootId, path, false, MaxFiles);

    public void RecordSearch(string query, SearchScope scope, bool content)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(query)) return;
        data.Searches.RemoveAll(s => s.Query == query && s.Scope == scope && s.Content == content);
        data.Searches.Add(new SearchHistoryItem { Query = query, Scope = scope, Content = content, At = Clock() });
        if (data.Searches.Count > MaxSearches) data.Searches.RemoveAt(0);
        Schedule();
    }

    /// <summary>Counts palette usage for "recently / frequently used" (nothing is recorded while history is disabled).</summary>
    public void RecordCommand(string id)
    {
        if (!Enabled) return;
        if (!data.Commands.TryGetValue(id, out var item))
        {
            item = new HistoryItem { Path = id };
            data.Commands[id] = item;
        }

        item.Count++;
        item.At = Clock();
        Schedule(notify: false);
    }

    private void Record(List<HistoryItem> list, string rootId, string path, bool directory, int max)
    {
        if (!Enabled || string.IsNullOrEmpty(rootId)) return;
        var item = list.FirstOrDefault(i => i.RootId == rootId && i.Path == path);
        if (item is null)
        {
            item = new HistoryItem { RootId = rootId, Path = path, IsDirectory = directory };
            list.Add(item);
        }

        item.Count++;
        item.At = Clock();
        if (list.Count > max)
        {
            // Drop the least valuable: oldest of the rarely used, but never the entry just recorded.
            var victim = list.Where(i => i != item).OrderBy(i => i.Count > 2 ? 1 : 0).ThenBy(i => i.At).First();
            list.Remove(victim);
        }

        Schedule();
    }

    public void RemoveRoot(string rootId)
    {
        data.Folders.RemoveAll(i => i.RootId == rootId);
        data.Files.RemoveAll(i => i.RootId == rootId);
        Schedule();
    }

    public async Task ClearAsync()
    {
        pendingSave?.Cancel();
        data = new HistoryData();
        await store.DeleteAsync(Key);
        Changed?.Invoke();
    }

    private void Schedule(bool notify = true)
    {
        dirty = true;
        if (notify) Changed?.Invoke();
        if (SaveDelayMs <= 0)
        {
            _ = FlushAsync();
            return;
        }

        pendingSave?.Cancel();
        var cts = pendingSave = new CancellationTokenSource();
        _ = Task.Delay(SaveDelayMs, cts.Token).ContinueWith(async t =>
        {
            if (!t.IsCanceled) await FlushAsync();
        }, TaskScheduler.Default);
    }

    public async Task FlushAsync()
    {
        if (!dirty) return;
        dirty = false;
        await store.SetAsync(Key, ExplorerJson.Serialize(data));
    }
}

/// <summary>Open tabs, restored after a refresh when the locations are still authorized.</summary>
public sealed class WorkspaceService(IKeyValueStore store)
{
    public const string Key = "workspace";

    public async Task<WorkspaceSnapshot?> LoadAsync() => ExplorerJson.Deserialize<WorkspaceSnapshot>(await store.GetAsync(Key));

    public Task<bool> SaveAsync(WorkspaceSnapshot snapshot) => store.SetAsync(Key, ExplorerJson.Serialize(snapshot));

    public Task<bool> ClearAsync() => store.DeleteAsync(Key);

    public static WorkspaceSnapshot Capture(IReadOnlyList<ExplorerTab> tabs, int activeTab, IEnumerable<TabSnapshot> closed) => new()
    {
        Tabs = tabs.Select(Capture).ToList(),
        ActiveTab = activeTab,
        ClosedTabs = closed.TakeLast(10).ToList(),
    };

    public static TabSnapshot Capture(ExplorerTab tab) => new()
    {
        Panes = tab.Panes.Select(PaneSnapshot.From).ToList(),
        ActivePane = tab.ActivePaneIndex,
    };
}
