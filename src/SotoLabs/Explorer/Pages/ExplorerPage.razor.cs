using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Pages;

/// <summary>
/// File Explorer workspace: tabs of one or two panes, the sidebar, preview, search and every
/// dialog. All user actions are commands (see ExplorerPage.Commands.cs) so that keys, buttons,
/// menus and the command palette share one implementation. The page never writes to the user's
/// files: every file-system call goes through <see cref="IReadOnlyFileSystem"/>.
/// </summary>
public partial class ExplorerPage : IAsyncDisposable
{
    [Inject] private BrowserFileSystemService Fs { get; set; } = default!;
    [Inject] private BrowserKeyValueStore Store { get; set; } = default!;
    [Inject] private NavigationService Nav { get; set; } = default!;
    [Inject] private ExplorerInterop Interop { get; set; } = default!;
    [Inject] private ExplorerSettingsService SettingsService { get; set; } = default!;
    [Inject] private BookmarkService Bookmarks { get; set; } = default!;
    [Inject] private HistoryService History { get; set; } = default!;
    [Inject] private WorkspaceService Workspace { get; set; } = default!;
    [Inject] private MountService Mounts { get; set; } = default!;
    [Inject] private CommandRegistry Commands { get; set; } = default!;
    [Inject] private KeyboardShortcutService Shortcuts { get; set; } = default!;
    [Inject] private FileIndexService Index { get; set; } = default!;
    [Inject] private FileSearchService SearchService { get; set; } = default!;
    [Inject] private QuickOpenService QuickOpen { get; set; } = default!;
    [Inject] private DirectoryAnalysisService Analysis { get; set; } = default!;
    [Inject] private NavigationManager NavigationManager { get; set; } = default!;

    private ElementReference root;
    private ElementReference searchInput;
    private ElementReference sidebarResizer;
    private ElementReference previewResizer;
    private DotNetObjectReference<ExplorerPage>? self;

    private bool ready;
    private bool disposed;
    private bool isMac;
    private bool darkSystem;
    private bool fullscreen;
    private string? startupError;

    private readonly List<ExplorerTab> tabs = [new()];
    private int activeTab;
    private readonly List<TabSnapshot> closedTabs = [];

    private readonly SidebarModel sidebar = new();
    private long sidebarKey;
    private long settingsVersion;

    private readonly FileView?[] fileViews = new FileView?[2];
    private readonly ColumnView?[] columnViews = new ColumnView?[2];
    private Sidebar? sidebarRef;
    private PreviewPane? previewRef;
    private QuickLookDialog? quickLookRef;
    private AddressBar? addressRef;

    private IReadOnlyList<KeyBinding> bindings = [];

    // Pending UI work done after the next render.
    private bool revealCursor;
    private bool revealSidebar;
    private readonly Dictionary<string, double> pendingScroll = new(StringComparer.Ordinal);
    private string? pendingFocus;
    /// <summary>Bumped by every focus request, so an earlier asynchronous one can tell it is stale.</summary>
    private int focusRequest;

    private ExplorerSettings S => SettingsService.Current;
    private ExplorerTab Tab => tabs[Math.Clamp(activeTab, 0, tabs.Count - 1)];
    private PaneState Pane => Tab.ActivePane;
    private int PaneIndex => Tab.ActivePaneIndex;

    private bool IsDark => S.Theme == ExplorerTheme.Dark || (S.Theme == ExplorerTheme.System && darkSystem);

    // ---- lifecycle ---------------------------------------------------------------------------

    protected override void OnInitialized()
    {
        Nav.PaneChanged += OnPaneChanged;
        Nav.LocationEntries = LocationEntries;
        Nav.LocationOf = LocationText;
        Mounts.Changed += OnMountsChanged;
        Bookmarks.Changed += OnBookmarksChanged;
        Index.Changed += OnIndexChanged;
        Index.ProgressChanged += OnIndexProgress;
        SettingsService.Changed += OnSettingsChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (disposed) return;
        if (firstRender)
        {
            await StartAsync();
            return;
        }

        if (!ready) return;
        await AfterRenderWorkAsync();
    }

    private async Task StartAsync()
    {
        self = DotNetObjectReference.Create(this);
        try
        {
            var init = await Interop.InitAsync(root, self);
            isMac = init.IsMac;
            darkSystem = init.DarkSystem;
            await Fs.InitAsync();
            await Task.WhenAll(SettingsService.LoadAsync(), Bookmarks.LoadAsync(), History.LoadAsync());
            History.Enabled = S.HistoryEnabled;
            Nav.ShowHidden = S.ShowHidden;
            if (!Store.Healthy) Toast("Browser storage is unavailable; settings and bookmarks will not be saved.", warn: true);
            await Mounts.RestoreAsync();
            if (Mounts.LastError is not null) Toast("Saved locations could not be restored: " + Mounts.LastError, warn: true);
            try
            {
                await Index.InitializeAsync();
            }
            catch (Exception ex)
            {
                Toast("Search indexes could not be loaded: " + ex.Message, warn: true);
            }

            RegisterCommands();
            await RefreshBindingsAsync();
            await Fs.InitDropTargetAsync(root, self);
            await RestoreWorkspaceAsync();
            ready = true;
            RebuildSidebar();
            StateHasChanged();
            await Task.Yield();
            await InitResizersAsync();
            await Interop.FocusRegionAsync("list", PaneIndex);
            if (S.IndexOnStartup) _ = IndexStaleOnStartupAsync();
        }
        catch (JSException ex)
        {
            startupError = ex.Message;
            StateHasChanged();
        }
    }

    private async Task IndexStaleOnStartupAsync()
    {
        foreach (var m in Mounts.Connected.ToList())
        {
            if (Index.IsBuilding(m.Id)) continue;
            if (!Index.HasIndex(m.Id) || await Index.CheckStaleAsync(m.Id)) StartIndex(m.Id, quiet: true);
        }
    }

    private async Task InitResizersAsync()
    {
        if (S.ShowSidebar) await Interop.InitResizerAsync(sidebarResizer, self!, nameof(OnResize), "sidebar", invert: false);
        if (S.ShowPreview) await Interop.InitResizerAsync(previewResizer, self!, nameof(OnResize), "preview", invert: true);
    }

    private bool resizersDirty;

    private async Task AfterRenderWorkAsync()
    {
        if (resizersDirty)
        {
            resizersDirty = false;
            await InitResizersAsync();
        }

        foreach (var (paneId, top) in pendingScroll.ToList())
        {
            var index = Tab.Panes.FindIndex(p => p.Id == paneId);
            if (index < 0) continue;
            pendingScroll.Remove(paneId);
            await SetScrollAsync(index, top);
            revealCursor = true;
        }

        if (revealCursor)
        {
            revealCursor = false;
            await RevealCursorAsync(PaneIndex);
        }

        if (revealSidebar && sidebarRef is not null)
        {
            revealSidebar = false;
            await sidebarRef.RevealCursorAsync();
        }

        if (pendingFocus is not null)
        {
            var region = pendingFocus;
            pendingFocus = null;
            await FocusRegionAsync(region);
        }
    }

    private async Task SetScrollAsync(int paneIndex, double top)
    {
        if (Tab.Panes[paneIndex].ViewMode == ViewMode.Columns)
        {
            if (columnViews[paneIndex] is { } c) await c.SetScrollTopAsync(top);
        }
        else if (fileViews[paneIndex] is { } v)
        {
            await v.SetScrollTopAsync(top);
        }
    }

    private async Task RevealCursorAsync(int paneIndex)
    {
        if (paneIndex >= Tab.Panes.Count) return;
        if (Tab.Panes[paneIndex].ViewMode == ViewMode.Columns)
        {
            if (columnViews[paneIndex] is { } c) await c.EnsureCursorVisibleAsync();
        }
        else if (fileViews[paneIndex] is { } v)
        {
            await v.EnsureCursorVisibleAsync();
        }
    }

    private async Task<int> PageRowsAsync()
    {
        if (Pane.ViewMode == ViewMode.Columns) return columnViews[PaneIndex] is { } c ? await c.PageRowsAsync() : 10;
        return fileViews[PaneIndex] is { } v ? await v.PageRowsAsync() : 10;
    }

    private async Task<double> ScrollTopAsync(int paneIndex)
    {
        try
        {
            if (Tab.Panes[paneIndex].ViewMode == ViewMode.Columns) return columnViews[paneIndex] is { } c ? await c.GetScrollTopAsync() : 0;
            return fileViews[paneIndex] is { } v ? await v.GetScrollTopAsync() : 0;
        }
        catch (JSException)
        {
            return 0;
        }
    }

    // ---- focus -------------------------------------------------------------------------------

    private async Task FocusRegionAsync(string region)
    {
        if (!Interop.Ready) return;
        switch (region)
        {
            case "list":
                // A navigation that finishes after the user reopened the address bar (Ctrl+L right
                // after Enter) must not pull focus back to the list: that would close the editor.
                if (addressRef is { IsEditing: true }) break;
                if (!await Interop.FocusRegionAsync("list", PaneIndex)) await Interop.FocusElementAsync(root);
                break;
            case "search":
                await Interop.FocusElementAsync(searchInput, select: true);
                break;
            default:
                await Interop.FocusRegionAsync(region);
                break;
        }
    }

    private void FocusAfterRender(string region)
    {
        pendingFocus = region;
        focusRequest++;
        StateHasChanged();
    }

    // ---- events from services ----------------------------------------------------------------

    private bool renderQueued;

    private void OnPaneChanged(PaneState pane)
    {
        if (!Tab.Panes.Contains(pane)) return;
        if (pane == Pane) SchedulePreview();
        QueueRender();
    }

    /// <summary>Coalesces bursts of service events (metadata chunks, search batches) into one render.</summary>
    private void QueueRender()
    {
        if (renderQueued || disposed) return;
        renderQueued = true;
        _ = InvokeAsync(async () =>
        {
            await Task.Yield();
            renderQueued = false;
            if (!disposed) StateHasChanged();
        });
    }

    private void OnMountsChanged()
    {
        RebuildSidebar();
        RefreshLocationsViews();
        QueueRender();
    }

    private void OnBookmarksChanged()
    {
        RebuildSidebar();
        QueueRender();
    }

    private void OnIndexChanged(string rootId)
    {
        QuickOpen.Reset();
        QueueRender();
    }

    private DateTime lastProgressRender;

    private void OnIndexProgress(IndexProgress progress)
    {
        if (!progress.Running || DateTime.UtcNow - lastProgressRender > TimeSpan.FromMilliseconds(250))
        {
            lastProgressRender = DateTime.UtcNow;
            QueueRender();
        }
    }

    private void OnSettingsChanged()
    {
        settingsVersion++;
        Nav.ShowHidden = S.ShowHidden;
        History.Enabled = S.HistoryEnabled;
        QueueRender();
    }

    private void RefreshLocationsViews()
    {
        foreach (var tab in tabs)
        {
            foreach (var pane in tab.Panes.Where(p => p.Location.IsEmpty))
            {
                pane.SetItems(LocationEntries(), showHidden: true);
            }
        }
    }

    // ---- JS callbacks ------------------------------------------------------------------------

    [JSInvokable]
    public async Task OnCommand(string command, string region, int pane)
    {
        if (!ready) return;
        // Any command (Enter, arrows, Backspace…) ends the current type-ahead word, so typing a name
        // right after opening a folder searches the new folder from scratch.
        typeAheadAt = DateTime.MinValue;
        if (pane >= 0 && pane < Tab.Panes.Count && Tab.ActivePaneIndex != pane)
        {
            Tab.ActivePaneIndex = pane;
            SchedulePreview();
        }

        // Keys pressed while a folder is still being read (e.g. Enter right after typing a name in
        // a folder that just opened) wait for its entries instead of acting on an empty list.
        if (region == "list" && Pane.Loading)
        {
            var waitingPane = Pane;
            for (var i = 0; i < 150 && waitingPane.Loading; i++) await Task.Delay(20);
            if (waitingPane != Pane) return;
            if (pendingTypeAhead is { Length: > 0 } letters)
            {
                pendingTypeAhead = null;
                if (Pane.TypeAhead(letters, true)) revealCursor = true;
            }
        }

        try
        {
            await Commands.ExecuteAsync(command, new CommandInvocation("key", region, pane));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Toast("Command failed: " + ex.Message, warn: true);
        }

        StateHasChanged();
    }

    private string typeAhead = "";
    private DateTime typeAheadAt;
    private string? pendingTypeAhead;

    [JSInvokable]
    public Task OnTypeAhead(string key, string region, int pane)
    {
        if (!ready) return Task.CompletedTask;
        var now = DateTime.UtcNow;
        var restart = now - typeAheadAt > TimeSpan.FromMilliseconds(900);
        typeAheadAt = now;
        typeAhead = restart ? key : typeAhead + key;
        if (region == "sidebar")
        {
            if (sidebar.TypeAhead(typeAhead)) BumpSidebar(reveal: true);
        }
        else
        {
            if (pane >= 0 && pane < Tab.Panes.Count) Tab.ActivePaneIndex = pane;
            if (Pane.Loading)
            {
                // The folder is still being read: apply the letters once its entries arrive.
                pendingTypeAhead = typeAhead;
                return Task.CompletedTask;
            }

            pendingTypeAhead = null;
            // Repeating one letter cycles through names starting with it.
            var prefix = typeAhead.Length > 1 && typeAhead.All(c => char.ToLowerInvariant(c) == char.ToLowerInvariant(typeAhead[0])) ? key : typeAhead;
            if (Pane.TypeAhead(prefix, restart || prefix.Length == 1)) AfterCursorMove();
        }

        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public Task OnColumnResized(string column, double width)
    {
        if (!Enum.TryParse<ListColumn>(column, out var col)) return Task.CompletedTask;
        var setting = S.Columns.FirstOrDefault(c => c.Column == col);
        if (setting is null) return Task.CompletedTask;
        setting.Width = (int)Math.Clamp(width, 48, 1200);
        _ = SettingsService.UpdateAsync(_ => { });
        return Task.CompletedTask;
    }

    [JSInvokable]
    public async Task OnResize(string id, double width, bool final)
    {
        var w = (int)Math.Round(width);
        if (id == "sidebar") S.SidebarWidth = Math.Clamp(w, 160, 600);
        else S.PreviewWidth = Math.Clamp(w, 220, 1200);
        StateHasChanged();
        if (final) await SettingsService.UpdateAsync(_ => { });
    }

    [JSInvokable]
    public async Task OnMountsDropped(MountInfo[] mounts, int unsupported)
    {
        var added = await Mounts.AddDroppedAsync(mounts);
        if (unsupported > 0) Toast($"{unsupported} dropped item(s) could not be added. Drop folders (not files); this browser may not support dropped folder access.", warn: true);
        if (added.Count > 0)
        {
            Toast(added.Count == 1 ? $"Added “{added[0].DisplayName}” (read-only)." : $"Added {added.Count} locations (read-only).");
            foreach (var m in added) AutoIndex(m);
            await GoAsync(Pane, PaneLocation.Folder(added[0].Id, ""));
        }

        StateHasChanged();
    }

    [JSInvokable]
    public Task OnSystemThemeChanged(bool dark)
    {
        darkSystem = dark;
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public Task OnFullscreenChanged(bool on)
    {
        fullscreen = on;
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public async Task OnPageHide()
    {
        await SaveWorkspaceNowAsync();
        await History.FlushAsync();
    }

    // ---- navigation --------------------------------------------------------------------------

    private IEnumerable<FileEntry> LocationEntries() =>
        Mounts.All.Select(m => new FileEntry(m.Id, NavigationService.LocationsParent, m.DisplayName, true));

    private string RootName(string rootId) => Mounts.NameOf(rootId);

    private string LocationText(FileEntry e) =>
        e.ParentPath == NavigationService.LocationsParent ? (Mounts.Find(e.RootId)?.StatusText ?? "") : EntryPath.Display(RootName(e.RootId), e.ParentPath);

    private static bool IsLocationEntry(FileEntry e) => e.ParentPath == NavigationService.LocationsParent;

    /// <summary>All pane navigation goes through here: records history, resets the filter, keeps the sidebar in step.</summary>
    private async Task GoAsync(PaneState pane, PaneLocation target, NavigationKind kind = NavigationKind.Push, string? focusName = null)
    {
        if (!target.IsEmpty && !target.IsSearch && Mounts.Find(target.RootId) is null)
        {
            Toast("That location is no longer mounted.", warn: true);
            return;
        }

        if (pane.Search is { } running && running.IsRunning && !(target.IsSearch && target == pane.Location)) FileSearchService.Cancel(running);
        if (pane.FilterText.Length > 0) pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
        if (pane == Pane && !searchFocused) searchText = target.Query ?? "";
        await Nav.NavigateAsync(pane, target, kind, focusName);
        AfterNavigate(pane);
    }

    private void AfterNavigate(PaneState pane)
    {
        var loc = pane.Location;
        if (!loc.IsEmpty && !loc.IsSearch) History.VisitFolder(loc.RootId, loc.Path);
        if (loc.IsSearch && (pane.Search is null || pane.Search.Query != loc.Query)) AttachSearch(pane, loc);
        if (pane.ScrollTop > 0) pendingScroll[pane.Id] = pane.ScrollTop;
        else revealCursor = true;
        if (pane == Pane)
        {
            if (pendingTypeAhead is { Length: > 0 } letters)
            {
                pendingTypeAhead = null;
                if (pane.TypeAhead(letters, true)) revealCursor = true;
            }

            SyncSidebarToPane();
            if (!searchFocused) searchText = loc.IsSearch ? loc.Query ?? "" : pane.FilterText;
        }

        SchedulePreview();
        SaveWorkspaceSoon();
        StateHasChanged();
    }

    private async Task GoFolderAsync(string rootId, string path, string? focusName = null, PaneState? pane = null)
    {
        var mount = Mounts.Find(rootId);
        if (mount is null) return;
        if (mount.Status is MountStatus.NeedsPermission or MountStatus.Unknown) await Mounts.ReconnectAsync(rootId);
        await GoAsync(pane ?? Pane, PaneLocation.Folder(rootId, path), focusName: focusName);
    }

    private async Task BackAsync()
    {
        var pane = Pane;
        pane.ScrollTop = await ScrollTopAsync(PaneIndex);
        if (await Nav.BackAsync(pane)) AfterNavigate(pane);
    }

    private async Task ForwardAsync()
    {
        var pane = Pane;
        pane.ScrollTop = await ScrollTopAsync(PaneIndex);
        if (await Nav.ForwardAsync(pane)) AfterNavigate(pane);
    }

    private async Task UpAsync()
    {
        var pane = Pane;
        if (pane.Location.IsEmpty) return;
        pane.ScrollTop = await ScrollTopAsync(PaneIndex);
        if (pane.FilterText.Length > 0) pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
        await Nav.UpAsync(pane);
        AfterNavigate(pane);
    }

    private async Task RefreshAsync()
    {
        var pane = Pane;
        if (!pane.Location.IsEmpty && !pane.Location.IsSearch)
        {
            var status = await Mounts.CheckAsync(pane.Location.RootId);
            if (status == MountStatus.NeedsPermission)
            {
                Toast("Permission to read this location has expired. Choose Reconnect to grant read access again.", warn: true);
            }
        }

        if (pane.Location.IsSearch)
        {
            pane.Search = null;
            AttachSearch(pane, pane.Location);
        }
        else
        {
            await Nav.RefreshAsync(pane);
        }

        sidebar.InvalidateChildren(pane.Location.RootId.Length > 0 ? pane.Location.RootId : null);
        RebuildSidebar();
        SchedulePreview();
    }

    /// <summary>Opens the entry at <paramref name="index"/>: folders navigate, files open Quick Look.</summary>
    private async Task OpenAsync(int index, bool newTab = false)
    {
        var pane = Pane;
        if (index < 0 || index >= pane.View.Count) return;
        var e = pane.View[index];
        if (IsLocationEntry(e))
        {
            if (newTab) await OpenInNewTabAsync(PaneLocation.Folder(e.RootId, ""));
            else await GoFolderAsync(e.RootId, "");
            return;
        }

        if (e.IsDirectory)
        {
            if (newTab) await OpenInNewTabAsync(PaneLocation.Folder(e.RootId, e.Path));
            else
            {
                pane.ScrollTop = await ScrollTopAsync(PaneIndex);
                await GoAsync(pane, PaneLocation.Folder(e.RootId, e.Path));
            }

            return;
        }

        if (newTab)
        {
            await OpenInNewTabAsync(PaneLocation.Folder(e.RootId, e.ParentPath), e.Name);
            return;
        }

        if (pane.Location.IsSearch && S.ShowPreview)
        {
            await RevealInFolderAsync(e);
            return;
        }

        await ShowQuickLookAsync();
    }

    /// <summary>Navigates to the folder containing <paramref name="e"/> and focuses it.</summary>
    private async Task RevealInFolderAsync(FileEntry e)
    {
        if (IsLocationEntry(e)) return;
        await GoAsync(Pane, PaneLocation.Folder(e.RootId, e.ParentPath), focusName: e.Name);
    }

    // ---- selection ---------------------------------------------------------------------------

    private void AfterCursorMove()
    {
        revealCursor = true;
        SchedulePreview();
        if (quickLook) quickLookEntry = Pane.Current;
    }

    private async Task OnRowClickAsync(int paneIndex, FileView.RowClick click)
    {
        ActivatePane(paneIndex);
        var pane = Tab.Panes[paneIndex];
        pane.Click(click.Index, click.Toggle, click.Range);
        AfterCursorMove();
        if (S.OpenBehavior == OpenBehavior.SingleClick && !click.Toggle && !click.Range && click.Index < pane.View.Count && pane.View[click.Index].IsDirectory)
        {
            await OpenAsync(click.Index);
        }
    }

    private async Task OnRowOpenAsync(int paneIndex, int index)
    {
        ActivatePane(paneIndex);
        Tab.Panes[paneIndex].MoveTo(index, extend: false);
        await OpenAsync(index);
    }

    private void ActivatePane(int paneIndex)
    {
        if (paneIndex == Tab.ActivePaneIndex || paneIndex >= Tab.Panes.Count) return;
        Tab.ActivePaneIndex = paneIndex;
        SyncSidebarToPane();
        if (!searchFocused) searchText = Pane.Location.IsSearch ? Pane.Location.Query ?? "" : Pane.FilterText;
        SchedulePreview();
        _ = RefreshBindingsAsync();
    }

    private void OnPaneFocus(int paneIndex)
    {
        if (paneIndex == Tab.ActivePaneIndex) return;
        ActivatePane(paneIndex);
        StateHasChanged();
    }

    private async Task OnSortAsync(int paneIndex, SortColumn column)
    {
        var pane = Tab.Panes[paneIndex];
        var descending = pane.Sort.Column == column ? !pane.Sort.Descending : column is SortColumn.Modified or SortColumn.Size;
        pane.SetSort(new SortSpec(column, descending, S.FoldersFirst), S.ShowHidden, LocationText);
        revealCursor = true;
        SaveWorkspaceSoon();
        await Task.CompletedTask;
    }

    private async Task OnColumnNavigateAsync(int paneIndex, ColumnView.ColumnNavigate nav)
    {
        ActivatePane(paneIndex);
        var pane = Tab.Panes[paneIndex];
        if (nav.IsDirectory) await GoAsync(pane, PaneLocation.Folder(nav.RootId, EntryPath.Combine(nav.FolderPath, nav.Name)));
        else await GoAsync(pane, PaneLocation.Folder(nav.RootId, nav.FolderPath), focusName: nav.Name);
    }

    private IReadOnlyList<FileEntry> Selection(PaneState? pane = null)
    {
        pane ??= Pane;
        var selected = pane.SelectedEntries.Where(e => !IsLocationEntry(e)).ToList();
        if (selected.Count > 0) return selected;
        return pane.Current is { } current && !IsLocationEntry(current) ? [current] : [];
    }

    // ---- preview -----------------------------------------------------------------------------

    private FileEntry? previewEntry;
    private CancellationTokenSource? previewDelay;

    /// <summary>Updates the preview pane shortly after the cursor settles (holding an arrow key does not load every file).</summary>
    private void SchedulePreview()
    {
        var target = Pane.Current;
        if (quickLook) quickLookEntry = target;
        if (ReferenceEquals(target, previewEntry)) return;
        previewDelay?.Cancel();
        if (!S.ShowPreview)
        {
            previewEntry = target;
            return;
        }

        var cts = previewDelay = new CancellationTokenSource();
        _ = InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(110, cts.Token);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            previewEntry = Pane.Current;
            if (previewEntry is { IsDirectory: false } f && !IsLocationEntry(f)) History.PreviewFile(f.RootId, f.Path);
            StateHasChanged();
        });
    }

    private long? SelectionBytes()
    {
        var sel = Pane.SelectedEntries.ToList();
        if (sel.Count < 2) return null;
        return sel.Where(e => !e.IsDirectory).Sum(e => e.Size ?? 0);
    }

    // ---- sidebar -----------------------------------------------------------------------------

    private void RebuildSidebar()
    {
        if (!ready) return;
        sidebar.Build(Mounts.All, Bookmarks.All, History.RecentFolders, RootName, S.ShowHidden);
        foreach (var node in sidebar.Nodes.Where(n => n.Expandable && n.Expanded && n.Kind is SidebarNodeKind.Mount or SidebarNodeKind.Folder))
        {
            if (sidebar.NeedsChildren(node.Key)) _ = LoadSidebarChildrenAsync(node);
        }

        if (sidebar.CursorKey is null || sidebar.Cursor is null) sidebar.CursorKey = sidebar.Nodes.FirstOrDefault(n => n.Focusable)?.Key;
        BumpSidebar();
    }

    private void BumpSidebar(bool reveal = false)
    {
        sidebarKey++;
        if (reveal) revealSidebar = true;
    }

    private async Task LoadSidebarChildrenAsync(SidebarNode node)
    {
        var mount = Mounts.Find(node.RootId);
        if (mount is null || !mount.IsAvailable)
        {
            sidebar.SetChildren(node.Key, null);
            return;
        }

        sidebar.BeginLoading(node.Key);
        var listing = await Nav.GetListingAsync(node.RootId, node.Path);
        sidebar.SetChildren(node.Key, listing.Ok
            ? listing.Entries.Where(e => e.IsDirectory && (S.ShowHidden || !e.IsHidden)).Select(e => e.Name).OrderBy(n => n, NaturalComparer.Instance).ToList()
            : null);
        RebuildSidebar();
        QueueRender();
    }

    private void SyncSidebarToPane()
    {
        var loc = Pane.Location;
        var key = loc.IsEmpty || loc.IsSearch ? null : SidebarModel.FolderKey(loc.RootId, loc.Path);
        if (sidebar.ActiveKey == key) return;
        sidebar.ActiveKey = key;
        if (key is null)
        {
            BumpSidebar();
            return;
        }

        // Expand the tree down to the current folder so it is visible, like a desktop explorer.
        sidebar.Reveal(loc.RootId, loc.Path);
        sidebar.CursorKey = key;
        RebuildSidebar();
        BumpSidebar(reveal: true);
    }

    private async Task OnSidebarClickAsync(Sidebar.NodeClick click)
    {
        sidebar.CursorKey = click.Node.Key;
        if (click.Twisty || click.Node.Kind is SidebarNodeKind.Section or SidebarNodeKind.Category)
        {
            sidebar.Toggle(click.Node);
            RebuildSidebar();
            return;
        }

        BumpSidebar();
        await OpenSidebarNodeAsync(click.Node, newTab: false);
    }

    private async Task OpenSidebarNodeAsync(SidebarNode node, bool newTab)
    {
        PaneLocation? target = null;
        string? focusName = null;
        SortSpec? sort = null;
        switch (node.Kind)
        {
            case SidebarNodeKind.Section or SidebarNodeKind.Category:
                sidebar.Toggle(node);
                RebuildSidebar();
                return;
            case SidebarNodeKind.Bookmark or SidebarNodeKind.SavedSearch when node.Bookmark is { } b:
                await OpenBookmarkAsync(b, newTab);
                return;
            case SidebarNodeKind.Smart when node.Smart is { } smart:
                target = PaneLocation.Search(smart.Query, SearchScope.AllLocations, title: smart.Name);
                sort = new SortSpec(smart.Sort, smart.Descending, S.FoldersFirst);
                break;
            case SidebarNodeKind.Mount when node.Mount is { } m:
                if (!m.IsAvailable)
                {
                    var status = await Mounts.ReconnectAsync(m.Id);
                    if (status != MountStatus.Connected)
                    {
                        Toast(status == MountStatus.Unavailable
                            ? $"“{m.DisplayName}” can't be found. It may have been moved or deleted; use Relocate to pick it again."
                            : $"Read access to “{m.DisplayName}” was not granted.", warn: true);
                        return;
                    }
                }

                target = PaneLocation.Folder(m.Id, "");
                break;
            case SidebarNodeKind.Folder or SidebarNodeKind.Recent:
                target = PaneLocation.Folder(node.RootId, node.Path);
                break;
        }

        if (target is null) return;
        if (newTab)
        {
            await OpenInNewTabAsync(target, focusName, sort);
            return;
        }

        if (sort is { } s) Pane.Sort = s;
        if (target.IsSearch) Pane.Search = null;
        await GoAsync(Pane, target, focusName: focusName);
    }

    private async Task OpenBookmarkAsync(Bookmark b, bool newTab = false)
    {
        var mount = Mounts.Find(b.RootId);
        if (b.Type != BookmarkType.Search || b.RootId.Length > 0)
        {
            if (mount is null)
            {
                Toast($"The location of “{b.Name}” is not mounted any more. Add the folder again and use Relocate.", warn: true);
                return;
            }

            if (!mount.IsAvailable && await Mounts.ReconnectAsync(mount.Id) != MountStatus.Connected)
            {
                Toast($"“{mount.DisplayName}” needs read permission (Reconnect) before “{b.Name}” can open.", warn: true);
                return;
            }
        }

        await Bookmarks.MarkAccessedAsync(b.Id);
        PaneLocation target;
        string? focus = null;
        SortSpec? sort = null;
        switch (b.Type)
        {
            case BookmarkType.Search:
                target = PaneLocation.Search(b.Query ?? "", b.Scope, b.RootId, b.Path, b.Name);
                if (b.SortBy is { } by) sort = new SortSpec(by, b.SortDescending, S.FoldersFirst);
                break;
            case BookmarkType.File:
                target = PaneLocation.Folder(b.RootId, EntryPath.Parent(b.Path));
                focus = EntryPath.Name(b.Path);
                break;
            default:
                target = PaneLocation.Folder(b.RootId, b.Path);
                break;
        }

        if (newTab)
        {
            await OpenInNewTabAsync(target, focus, sort);
            return;
        }

        if (sort is { } s) Pane.Sort = s;
        if (target.IsSearch) Pane.Search = null;
        await GoAsync(Pane, target, focusName: focus);
        if (b.Type == BookmarkType.File && focus is not null && Pane.Current?.Name == focus && !S.ShowPreview) await ShowQuickLookAsync();
        pendingFocus = "list";
        focusRequest++;
    }

    // ---- tabs --------------------------------------------------------------------------------

    private async Task OpenInNewTabAsync(PaneLocation target, string? focusName = null, SortSpec? sort = null)
    {
        var tab = new ExplorerTab();
        tab.Panes[0].ViewMode = Pane.ViewMode;
        tab.Panes[0].Sort = sort ?? new SortSpec(SortColumn.Name, false, S.FoldersFirst);
        tabs.Insert(activeTab + 1, tab);
        await SwitchTabAsync(activeTab + 1);
        await GoAsync(tab.Panes[0], target, NavigationKind.Replace, focusName);
        FocusAfterRender("list");
    }

    private async Task SwitchTabAsync(int index)
    {
        if (tabs.Count == 0) return;
        index = (index % tabs.Count + tabs.Count) % tabs.Count;
        if (index == activeTab && ready) return;
        Pane.ScrollTop = await ScrollTopAsync(PaneIndex);
        activeTab = index;
        quickLook = false;
        Array.Clear(fileViews);
        Array.Clear(columnViews);
        foreach (var pane in Tab.Panes)
        {
            if (pane.ScrollTop > 0) pendingScroll[pane.Id] = pane.ScrollTop;
            if (pane.Location.IsSearch && pane.Search is null) AttachSearch(pane, pane.Location);
        }

        SyncSidebarToPane();
        searchText = Pane.Location.IsSearch ? Pane.Location.Query ?? "" : Pane.FilterText;
        SchedulePreview();
        await RefreshBindingsAsync();
        SaveWorkspaceSoon();
        FocusAfterRender("list");
    }

    private async Task CloseTabAsync(int index)
    {
        if (index < 0 || index >= tabs.Count) return;
        var tab = tabs[index];
        closedTabs.Add(WorkspaceService.Capture(tab));
        if (closedTabs.Count > 20) closedTabs.RemoveAt(0);
        foreach (var pane in tab.Panes)
        {
            Nav.Cancel(pane);
            FileSearchService.Cancel(pane.Search);
        }

        if (tabs.Count == 1)
        {
            // Closing the last tab leaves a fresh one at the Locations view.
            tabs[0] = new ExplorerTab();
            activeTab = 0;
            await GoAsync(tabs[0].Panes[0], PaneLocation.None, NavigationKind.Replace);
            FocusAfterRender("list");
            return;
        }

        tabs.RemoveAt(index);
        var next = index < activeTab ? activeTab - 1 : Math.Min(activeTab, tabs.Count - 1);
        activeTab = -1;
        await SwitchTabAsync(next);
    }

    private async Task ReopenClosedTabAsync()
    {
        if (closedTabs.Count == 0) return;
        var snap = closedTabs[^1];
        closedTabs.RemoveAt(closedTabs.Count - 1);
        var tab = await RestoreTabAsync(snap);
        tabs.Insert(activeTab + 1, tab);
        activeTab = -1;
        await SwitchTabAsync(tabs.IndexOf(tab));
    }

    private async Task CloseOtherTabsAsync()
    {
        var keep = Tab;
        foreach (var t in tabs.Where(t => t != keep).ToList()) closedTabs.Add(WorkspaceService.Capture(t));
        tabs.RemoveAll(t => t != keep);
        activeTab = 0;
        SaveWorkspaceSoon();
        await RefreshBindingsAsync();
    }

    private async Task MoveTabAsync(int delta)
    {
        var to = activeTab + delta;
        if (to < 0 || to >= tabs.Count) return;
        (tabs[activeTab], tabs[to]) = (tabs[to], tabs[activeTab]);
        activeTab = to;
        SaveWorkspaceSoon();
        await Task.CompletedTask;
    }

    private async Task DuplicateTabAsync()
    {
        var tab = await RestoreTabAsync(WorkspaceService.Capture(Tab));
        tabs.Insert(activeTab + 1, tab);
        activeTab = -1;
        await SwitchTabAsync(tabs.IndexOf(tab));
    }

    // ---- dual pane ---------------------------------------------------------------------------

    private async Task ToggleDualPaneAsync()
    {
        var tab = Tab;
        if (tab.DualPane)
        {
            var other = tab.Panes[1 - tab.ActivePaneIndex];
            Nav.Cancel(other);
            FileSearchService.Cancel(other.Search);
            var keep = tab.ActivePane;
            tab.Panes.Clear();
            tab.Panes.Add(keep);
            tab.ActivePaneIndex = 0;
            fileViews[1] = null;
            columnViews[1] = null;
        }
        else
        {
            var pane = new PaneState { ViewMode = Pane.ViewMode, Sort = Pane.Sort with { Column = Pane.Sort.Column == SortColumn.Relevance ? SortColumn.Name : Pane.Sort.Column } };
            tab.Panes.Add(pane);
            var loc = Pane.Location.IsSearch ? PaneLocation.Folder(Pane.Location.RootId, Pane.Location.Path) : Pane.Location;
            if (loc.RootId.Length == 0) loc = PaneLocation.None;
            await GoAsync(pane, loc, NavigationKind.Replace);
            tab.ActivePaneIndex = 1;
        }

        await RefreshBindingsAsync();
        SaveWorkspaceSoon();
        FocusAfterRender("list");
    }

    // ---- workspace persistence ---------------------------------------------------------------

    private CancellationTokenSource? workspaceDelay;

    private void SaveWorkspaceSoon()
    {
        if (!ready) return;
        workspaceDelay?.Cancel();
        var cts = workspaceDelay = new CancellationTokenSource();
        _ = InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(600, cts.Token);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            await SaveWorkspaceNowAsync();
        });
    }

    private async Task SaveWorkspaceNowAsync()
    {
        if (!ready || !S.RestoreTabs) return;
        try
        {
            Pane.ScrollTop = await ScrollTopAsync(PaneIndex);
        }
        catch (JSDisconnectedException)
        {
        }

        await Workspace.SaveAsync(WorkspaceService.Capture(tabs, activeTab, closedTabs));
    }

    private async Task RestoreWorkspaceAsync()
    {
        tabs.Clear();
        var snapshot = S.RestoreTabs ? await Workspace.LoadAsync() : null;
        if (snapshot is { Tabs.Count: > 0 })
        {
            foreach (var t in snapshot.Tabs.Take(30)) tabs.Add(await RestoreTabAsync(t, load: false));
            closedTabs.AddRange(snapshot.ClosedTabs.TakeLast(20));
            activeTab = Math.Clamp(snapshot.ActiveTab, 0, tabs.Count - 1);
        }
        else
        {
            tabs.Add(new ExplorerTab());
            activeTab = 0;
            tabs[0].Panes[0].ViewMode = S.DefaultView;
            tabs[0].Panes[0].Sort = new SortSpec(SortColumn.Name, false, S.FoldersFirst);
            // Mounts were restored before this tab existed, so list them now (the Locations view).
            tabs[0].Panes[0].SetItems(LocationEntries(), showHidden: true);
        }

        ready = true;
        // Startup location (a bookmark) takes precedence for a fresh workspace.
        if ((snapshot is null || snapshot.Tabs.Count == 0) && S.StartupBookmarkId is { } id && Bookmarks.Find(id) is { } b && Mounts.Find(b.RootId)?.IsAvailable == true)
        {
            await OpenBookmarkAsync(b);
        }

        foreach (var tab in tabs)
        {
            foreach (var pane in tab.Panes)
            {
                await ShowRestoredAsync(pane, eager: tab == Tab);
            }
        }

        ready = false;
    }

    private readonly Dictionary<string, PaneSnapshot> deferred = new(StringComparer.Ordinal);

    private async Task<ExplorerTab> RestoreTabAsync(TabSnapshot snap, bool load = true)
    {
        var tab = new ExplorerTab();
        for (var i = 0; i < Math.Min(2, snap.Panes.Count); i++)
        {
            if (i > 0) tab.Panes.Add(new PaneState());
            var p = snap.Panes[i];
            var pane = tab.Panes[i];
            pane.ViewMode = p.ViewMode;
            pane.Sort = new SortSpec(p.SortBy, p.SortDescending, S.FoldersFirst);
            pane.History.Load(p.Back.Where(e => e.Location.IsEmpty || Mounts.Find(e.Location.RootId) is not null || e.Location.IsSearch),
                p.Forward.Where(e => e.Location.IsEmpty || Mounts.Find(e.Location.RootId) is not null || e.Location.IsSearch));
            deferred[pane.Id] = p;
            if (load) await ShowRestoredAsync(pane, eager: true);
        }

        tab.ActivePaneIndex = Math.Clamp(snap.ActivePane, 0, tab.Panes.Count - 1);
        return tab;
    }

    private async Task ShowRestoredAsync(PaneState pane, bool eager)
    {
        if (!deferred.Remove(pane.Id, out var p)) return;
        var loc = p.Location;
        if (!loc.IsEmpty && !loc.IsSearch && Mounts.Find(loc.RootId) is null) loc = PaneLocation.None;
        pane.Location = PaneLocation.None;
        await Nav.NavigateAsync(pane, loc, NavigationKind.Replace, p.Selected, p.ScrollTop);
        if (loc.IsSearch && eager) AttachSearch(pane, loc);
        if (p.ScrollTop > 0) pendingScroll[pane.Id] = p.ScrollTop;
    }

    // ---- toasts ------------------------------------------------------------------------------

    private sealed record ToastMessage(long Id, string Text, bool Warn);

    private readonly List<ToastMessage> toasts = [];
    private long toastId;

    private void Toast(string text, bool warn = false)
    {
        var toast = new ToastMessage(++toastId, text, warn);
        toasts.Add(toast);
        if (toasts.Count > 4) toasts.RemoveAt(0);
        _ = InvokeAsync(async () =>
        {
            await Task.Delay(warn ? 7000 : 3500);
            toasts.Remove(toast);
            if (!disposed) StateHasChanged();
        });
        QueueRender();
    }

    // ---- disposal ----------------------------------------------------------------------------

    public async ValueTask DisposeAsync()
    {
        disposed = true;
        Nav.PaneChanged -= OnPaneChanged;
        Mounts.Changed -= OnMountsChanged;
        Bookmarks.Changed -= OnBookmarksChanged;
        Index.Changed -= OnIndexChanged;
        Index.ProgressChanged -= OnIndexProgress;
        SettingsService.Changed -= OnSettingsChanged;
        previewDelay?.Cancel();
        workspaceDelay?.Cancel();
        searchDelay?.Cancel();
        foreach (var pane in tabs.SelectMany(t => t.Panes))
        {
            Nav.Cancel(pane);
            FileSearchService.Cancel(pane.Search);
        }

        AnalysisCancel();
        try
        {
            if (ready)
            {
                await SaveWorkspaceNowAsync();
                await History.FlushAsync();
            }

            await Interop.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }

        self?.Dispose();
    }
}
