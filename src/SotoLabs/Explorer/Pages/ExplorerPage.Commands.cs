using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using Ctx = SotoLabs.Explorer.Models.CommandContext;

namespace SotoLabs.Explorer.Pages;

/// <summary>The command registry: every action with its default shortcuts and availability.</summary>
public partial class ExplorerPage
{
    private void Add(string id, string title, string category, Func<CommandInvocation, Task> run, string[]? keys = null, string[]? mac = null,
        string context = Ctx.Global, bool inputs = false, bool palette = true, Func<bool>? when = null, string? keywords = null,
        string description = "", bool vim = false, bool focus = false)
    {
        Commands.Register(new ExplorerCommand
        {
            Id = id,
            Title = title,
            Category = category,
            Description = description,
            Keys = keys ?? [],
            MacKeys = mac,
            Context = context,
            AllowInInputs = inputs,
            FocusesInput = focus,
            InPalette = palette,
            IsAvailable = when,
            Keywords = keywords,
            Vim = vim,
            Execute = run,
        });
    }

    private static Func<CommandInvocation, Task> Sync(Action action) => _ =>
    {
        action();
        return Task.CompletedTask;
    };

    private bool HasFolder => !Pane.Location.IsEmpty && !Pane.Location.IsSearch;
    private bool HasRoot => Pane.Location.RootId.Length > 0;
    private bool HasCurrent => Pane.Current is { } c && !IsLocationEntry(c);
    private bool HasFile => Pane.Current is { IsDirectory: false } c && !IsLocationEntry(c);
    private bool HasSelection => Selection().Count > 0;

    private void RegisterCommands()
    {
        Commands.Clear();

        // ---- navigation ----
        Add("nav.back", "Go back", "Navigation", _ => BackAsync(), ["alt+arrowleft", "mod+["], when: () => Pane.History.CanGoBack);
        Add("nav.forward", "Go forward", "Navigation", _ => ForwardAsync(), ["alt+arrowright", "mod+]"], when: () => Pane.History.CanGoForward);
        Add("nav.up", "Go to parent folder", "Navigation", _ => UpAsync(), ["alt+arrowup"], ["alt+arrowup", "mod+arrowup"], when: () => !Pane.Location.IsEmpty);
        Add("nav.refresh", "Refresh", "Navigation", _ => RefreshAsync(), ["f5", "alt+r"], keywords: "reload re-read");
        Add("nav.address", "Edit address", "Navigation", async _ =>
        {
            if (addressRef is not null) await addressRef.BeginEditAsync();
        }, ["mod+l", "alt+d"], keywords: "path location breadcrumb type path", focus: true);
        Add("nav.locations", "Go to all locations", "Navigation", _ => GoAsync(Pane, PaneLocation.None), ["alt+home"], keywords: "home start mounted");
        Add("nav.startup", "Go to startup location", "Navigation", async _ =>
        {
            if (S.StartupBookmarkId is { } id && Bookmarks.Find(id) is { } b) await OpenBookmarkAsync(b);
            else await GoAsync(Pane, PaneLocation.None);
        }, ["g h"], context: Ctx.List, vim: true, palette: false);

        // ---- palette & search ----
        Add("palette.commands", "Show all commands", "General", _ => OpenPaletteAsync("commands"), ["mod+k", "mod+shift+p"], inputs: true, palette: false, focus: true);
        Add("palette.quickOpen", "Quick Open file or folder", "General", _ => OpenPaletteAsync("files"), ["mod+p", "mod+e"], inputs: true, keywords: "go to file find jump", focus: true);
        Add("palette.bookmarks", "Go to bookmark", "Bookmarks", _ => OpenPaletteAsync("files", "@"), ["mod+shift+b"], inputs: true, focus: true);
        Add("palette.vimQuickOpen", "Quick Open (Vim)", "General", _ => OpenPaletteAsync("files"), ["f"], context: Ctx.List, vim: true, palette: false, focus: true);
        Add("palette.vimBookmarks", "Go to bookmark (Vim)", "Bookmarks", _ => OpenPaletteAsync("files", "@"), ["b"], context: Ctx.List, vim: true, palette: false, focus: true);
        Add("search.here", "Search this folder and subfolders", "Search", _ => FocusSearchAsync(SearchScope.Subtree, false), ["mod+f"], inputs: true,
            keywords: "find filter", focus: true);
        Add("search.all", "Search all locations", "Search", _ => FocusSearchAsync(SearchScope.AllLocations, false), ["mod+shift+f"], inputs: true,
            keywords: "find everywhere global", focus: true);
        Add("search.filter", "Filter current folder", "Search", _ => FocusSearchAsync(SearchScope.CurrentFolder, false), ["mod+alt+f", "/"],
            keywords: "narrow type to filter", focus: true);
        Add("search.content", "Search file contents", "Search", _ => FocusSearchAsync(null, true), ["mod+shift+h"], inputs: true,
            keywords: "grep text inside find in files", focus: true);
        Add("search.cancel", "Cancel search", "Search", Sync(() => FileSearchService.Cancel(Pane.Search)), when: () => Pane.Search?.IsRunning == true);
        Add("search.save", "Save this search…", "Search", Sync(() => OpenBookmarkDialog(null, search: true)), when: () => Pane.Location.IsSearch);
        Add("search.syntax", "Search syntax reference", "Help", Sync(() => OpenHelp("search")), keywords: "operators ext: size: modified:");

        // ---- view ----
        Add("view.help", "Keyboard shortcuts and help", "Help", Sync(() => OpenHelp("shortcuts")), ["?", "f1", "mod+/"], keywords: "keys reference cheat sheet");
        Add("view.preview", "Toggle preview pane", "View", _ => TogglePreviewAsync(), ["shift+space", "alt+p"]);
        Add("view.sidebar", "Toggle sidebar", "View", _ => UpdateSettingAsync(s => s.ShowSidebar = !s.ShowSidebar), ["mod+b"]);
        Add("view.details", "Details view", "View", _ => SetViewAsync(ViewMode.Details), ["mod+alt+1"]);
        Add("view.list", "List view", "View", _ => SetViewAsync(ViewMode.List), ["mod+alt+2"]);
        Add("view.grid", "Grid view", "View", _ => SetViewAsync(ViewMode.Grid), ["mod+alt+3"], keywords: "icons thumbnails tiles");
        Add("view.columns", "Column view", "View", _ => SetViewAsync(ViewMode.Columns), ["mod+alt+4"], keywords: "miller finder");
        Add("view.dual", "Toggle dual pane", "View", _ => ToggleDualPaneAsync(), ["mod+\\", "alt+shift+d"], keywords: "split two panes commander");
        Add("pane.switch", "Switch to other pane", "View", _ => SwitchPaneAsync(), ["tab", "shift+tab"], context: Ctx.List, when: () => Tab.DualPane);
        Add("view.fullscreen", "Toggle full screen", "View", async _ => await Interop.ToggleFullscreenAsync(root), ["f11", "alt+shift+f"],
            description: "Full screen also lets File Explorer use Ctrl+T, Ctrl+W and Ctrl+Tab where the browser supports keyboard lock.");
        Add("view.hidden", "Toggle hidden files", "View", _ => ToggleHiddenAsync(), ["alt+h"], keywords: "dotfiles show hide");
        Add("view.theme", "Cycle theme (system, light, dark)", "View", _ => UpdateSettingAsync(s => s.Theme = s.Theme switch
        {
            ExplorerTheme.System => ExplorerTheme.Light,
            ExplorerTheme.Light => ExplorerTheme.Dark,
            _ => ExplorerTheme.System,
        }), keywords: "dark light mode appearance");
        Add("view.density", "Toggle compact / comfortable rows", "View", _ => UpdateSettingAsync(s => s.Density = s.Density == Density.Compact ? Density.Comfortable : Density.Compact),
            keywords: "density spacing");
        Add("view.foldersFirst", "Toggle folders first", "View", _ => UpdateSettingAsync(s => s.FoldersFirst = !s.FoldersFirst, resort: true));
        Add("view.sortName", "Sort by name", "View", _ => OnSortAsync(PaneIndex, SortColumn.Name), palette: true);
        Add("view.sortModified", "Sort by date modified", "View", _ => OnSortAsync(PaneIndex, SortColumn.Modified));
        Add("view.sortSize", "Sort by size", "View", _ => OnSortAsync(PaneIndex, SortColumn.Size));
        Add("view.sortType", "Sort by type", "View", _ => OnSortAsync(PaneIndex, SortColumn.Type));
        Add("view.columnsConfig", "Choose columns…", "View", Sync(() => OpenSettings("columns")));

        // ---- tabs ----
        Add("tab.new", "New tab", "Tabs", _ => OpenInNewTabAsync(Pane.Location.IsSearch ? PaneLocation.Folder(Pane.Location.RootId, Pane.Location.Path) is { RootId.Length: > 0 } f ? f : PaneLocation.None : Pane.Location),
            ["mod+t", "alt+t"]);
        Add("tab.close", "Close tab", "Tabs", _ => CloseTabAsync(activeTab), ["mod+w", "alt+w"]);
        Add("tab.next", "Next tab", "Tabs", _ => SwitchTabAsync(activeTab + 1), ["mod+tab", "alt+pagedown"], ["ctrl+tab", "alt+pagedown"], when: () => tabs.Count > 1);
        Add("tab.previous", "Previous tab", "Tabs", _ => SwitchTabAsync(activeTab - 1), ["mod+shift+tab", "alt+pageup"], ["ctrl+shift+tab", "alt+pageup"], when: () => tabs.Count > 1);
        Add("tab.reopen", "Reopen closed tab", "Tabs", _ => ReopenClosedTabAsync(), ["mod+shift+t", "alt+shift+t"], when: () => closedTabs.Count > 0);
        Add("tab.duplicate", "Duplicate tab", "Tabs", _ => DuplicateTabAsync());
        Add("tab.closeOthers", "Close other tabs", "Tabs", _ => CloseOtherTabsAsync(), when: () => tabs.Count > 1);
        Add("tab.closeAll", "Close all tabs", "Tabs", async _ =>
        {
            await CloseOtherTabsAsync();
            await CloseTabAsync(0);
        });
        Add("tab.moveLeft", "Move tab left", "Tabs", _ => MoveTabAsync(-1), ["alt+shift+pageup"], when: () => activeTab > 0);
        Add("tab.moveRight", "Move tab right", "Tabs", _ => MoveTabAsync(1), ["alt+shift+pagedown"], when: () => activeTab < tabs.Count - 1);

        // ---- bookmarks ----
        Add("bookmark.toggle", "Bookmark this folder", "Bookmarks", _ => BookmarkCurrentFolderAsync(), ["mod+d"], when: () => HasFolder || Pane.Location.IsSearch,
            keywords: "favorite star add");
        Add("bookmark.selected", "Bookmark selected item", "Bookmarks", Sync(() => OpenBookmarkDialog(Pane.Current)), ["mod+shift+d"], when: () => HasCurrent);
        Add("bookmark.manage", "Manage bookmarks…", "Bookmarks", Sync(OpenBookmarkManager), ["mod+shift+o"], keywords: "favorites organize");
        for (var n = 1; n <= 9; n++)
        {
            var slot = n;
            Add($"bookmark.pinned{slot}", $"Open pinned favorite {slot}", "Bookmarks", _ => OpenPinnedAsync(slot), [$"alt+{slot}"], [$"ctrl+{slot}"],
                palette: false, when: () => Bookmarks.Pinned.Count >= slot);
        }

        // ---- locations ----
        Add("location.add", "Add folder (read-only)…", "Locations", _ => AddLocationAsync(), ["mod+o"], keywords: "mount open folder directory picker");
        Add("location.addSnapshot", "Add folder snapshot (fallback)…", "Locations", _ => AddSnapshotAsync(),
            keywords: "upload webkitdirectory firefox safari", description: "Reads a one-time copy of a folder's file list in browsers without folder access.");
        Add("location.manage", "Manage locations and indexes…", "Locations", Sync(() => OpenDialog("locations")), ["mod+shift+m"], keywords: "mounts index reconnect remove");
        Add("location.reconnect", "Reconnect this location", "Locations", _ => ReconnectAsync(Pane.Location.RootId), when: () => HasRoot && Mounts.Find(Pane.Location.RootId)?.IsAvailable == false,
            keywords: "permission grant");
        Add("location.reconnectAll", "Reconnect all locations", "Locations", _ => ReconnectAllAsync(), when: () => Mounts.All.Any(m => m.Status == MountStatus.NeedsPermission));
        Add("index.build", "Build search index for this location", "Search", Sync(() => StartIndex(Pane.Location.RootId)), when: () => HasRoot && !Index.IsBuilding(Pane.Location.RootId),
            keywords: "index metadata fast search");
        Add("index.cancel", "Cancel indexing", "Search", Sync(() => Index.CancelBuild(Pane.Location.RootId)), when: () => HasRoot && Index.IsBuilding(Pane.Location.RootId));
        Add("analyze.folder", "Analyze this folder…", "Tools", _ => StartAnalysisAsync(), ["alt+shift+a"], when: () => HasFolder,
            keywords: "disk usage size largest duplicates statistics");
        Add("dev.largest", "Largest files here", "Tools", _ => RunPresetSearchAsync("type:file", SortColumn.Size, true, "Largest files"), when: () => HasFolder);
        Add("dev.recent", "Recently modified here", "Tools", _ => RunPresetSearchAsync("type:file modified:last7days", SortColumn.Modified, true, "Recently modified"), when: () => HasFolder);
        Add("dev.recentSource", "Recently modified source code here", "Tools", _ => RunPresetSearchAsync("type:code modified:last30days", SortColumn.Modified, true, "Recent source"),
            when: () => HasFolder);
        Add("dev.extensions", "File types in this folder", "Tools", Sync(() => OpenDialog("extensions")), when: () => HasFolder && Pane.SourceCount > 0,
            keywords: "extension summary statistics");

        // ---- file actions (all read-only) ----
        Add("file.quickLook", "Quick Look", "File", _ => ToggleQuickLookAsync(), ["space"], context: Ctx.List, when: () => HasCurrent);
        Add("file.properties", "Properties", "File", Sync(() => OpenProperties(Pane.Current)), ["f2", "alt+enter"], context: Ctx.List, when: () => HasCurrent,
            keywords: "info details metadata");
        Add("file.download", "Download a copy", "File", _ => DownloadAsync(), ["mod+s"], when: () => Selection().Any(e => !e.IsDirectory),
            keywords: "save export");
        Add("file.notepad", "Open a copy in Notepad", "File", _ => OpenInNotepadAsync(Pane.Current), ["alt+n"], when: () => HasFile && FileKinds.IsText(Pane.Current!.Extension, Pane.Current!.Name),
            description: "Notepad gets an independent copy; changes are never written back to this file.");
        Add("file.reveal", "Show in folder", "File", _ => RevealInFolderAsync(Pane.Current!), ["mod+shift+r"], when: () => HasCurrent && Pane.Location.IsSearch);
        Add("file.copyName", "Copy name", "Clipboard", _ => CopyAsync(Selection().Select(e => e.Name), "name"), ["mod+c"], context: Ctx.List, when: () => HasSelection);
        Add("file.copyPath", "Copy relative path", "Clipboard", _ => CopyAsync(Selection().Select(e => EntryPath.Display(RootName(e.RootId), e.Path)), "path"),
            ["mod+shift+c"], context: Ctx.List, when: () => HasSelection);
        Add("file.copyNameNoExt", "Copy name without extension", "Clipboard", _ => CopyAsync(Selection().Select(e => e.IsDirectory ? e.Name : EntryPath.WithoutExtension(e.Name)), "name"),
            when: () => HasSelection);
        Add("file.copyInnerPath", "Copy path inside location", "Clipboard", _ => CopyAsync(Selection().Select(e => e.Path), "path"), when: () => HasSelection,
            keywords: "relative path without location name");
        Add("file.copyFolderPath", "Copy current folder path", "Clipboard", _ => CopyAsync([EntryPath.Display(RootName(Pane.Location.RootId), Pane.Location.Path)], "path"),
            when: () => HasFolder);

        // ---- list keys ----
        Add("list.down", "Next item", "Selection", _ => MoveAsync(0, 1, false), ["arrowdown", "j"], context: Ctx.List, palette: false);
        Add("list.up", "Previous item", "Selection", _ => MoveAsync(0, -1, false), ["arrowup", "k"], context: Ctx.List, palette: false);
        Add("list.downExtend", "Extend selection down", "Selection", _ => MoveAsync(0, 1, true), ["shift+arrowdown"], context: Ctx.List, palette: false);
        Add("list.upExtend", "Extend selection up", "Selection", _ => MoveAsync(0, -1, true), ["shift+arrowup"], context: Ctx.List, palette: false);
        Add("list.left", "Left / parent folder", "Selection", _ => HorizontalAsync(-1, false), ["arrowleft"], context: Ctx.List, palette: false);
        Add("list.right", "Right / open folder", "Selection", _ => HorizontalAsync(1, false), ["arrowright"], context: Ctx.List, palette: false);
        Add("list.leftExtend", "Extend selection left", "Selection", _ => HorizontalAsync(-1, true), ["shift+arrowleft"], context: Ctx.List, palette: false);
        Add("list.rightExtend", "Extend selection right", "Selection", _ => HorizontalAsync(1, true), ["shift+arrowright"], context: Ctx.List, palette: false);
        Add("list.home", "First item", "Selection", _ => EdgeAsync(false, false), ["home", "g g"], context: Ctx.List, palette: false);
        Add("list.end", "Last item", "Selection", _ => EdgeAsync(true, false), ["end", "shift+g"], context: Ctx.List, palette: false);
        Add("list.homeExtend", "Select to first item", "Selection", _ => EdgeAsync(false, true), ["shift+home"], context: Ctx.List, palette: false);
        Add("list.endExtend", "Select to last item", "Selection", _ => EdgeAsync(true, true), ["shift+end"], context: Ctx.List, palette: false);
        Add("list.pageDown", "Page down", "Selection", _ => PageAsync(1, false), ["pagedown"], context: Ctx.List, palette: false);
        Add("list.pageUp", "Page up", "Selection", _ => PageAsync(-1, false), ["pageup"], context: Ctx.List, palette: false);
        Add("list.pageDownExtend", "Select page down", "Selection", _ => PageAsync(1, true), ["shift+pagedown"], context: Ctx.List, palette: false);
        Add("list.pageUpExtend", "Select page up", "Selection", _ => PageAsync(-1, true), ["shift+pageup"], context: Ctx.List, palette: false);
        Add("list.open", "Open", "File", _ => OpenAsync(Pane.Cursor), ["enter", "l"], context: Ctx.List, palette: false, when: () => Pane.Current is not null);
        Add("list.openNewTab", "Open in new tab", "File", _ => OpenAsync(Pane.Cursor, newTab: true), ["mod+enter"], context: Ctx.List, when: () => Pane.Current is not null);
        Add("list.parent", "Parent folder", "Navigation", _ => UpAsync(), ["backspace", "h"], context: Ctx.List, palette: false);
        Add("list.toggle", "Toggle selection of item", "Selection", Sync(() =>
        {
            if (Pane.Cursor >= 0) Pane.Toggle(Pane.Cursor);
        }), ["mod+space", "insert"], context: Ctx.List, palette: false);
        Add("list.selectAll", "Select all", "Selection", Sync(() =>
        {
            Pane.SelectAll();
            SchedulePreview();
        }), ["mod+a"], context: Ctx.List);
        Add("list.invert", "Invert selection", "Selection", Sync(InvertSelection));
        Add("list.clear", "Clear filter or selection", "Selection", _ => EscapeListAsync(), ["escape"], context: Ctx.List, palette: false);
        Add("list.menu", "Show actions for item", "File", _ => ShowListMenuAsync(null), ["shift+f10", "contextmenu"], context: Ctx.List, palette: false);

        // ---- sidebar keys ----
        Add("sidebar.down", "Next", "Sidebar", Sync(() => SidebarMove(1)), ["arrowdown", "j"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.up", "Previous", "Sidebar", Sync(() => SidebarMove(-1)), ["arrowup", "k"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.home", "First", "Sidebar", Sync(() =>
        {
            sidebar.MoveToEdge(false);
            BumpSidebar(true);
        }), ["home"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.end", "Last", "Sidebar", Sync(() =>
        {
            sidebar.MoveToEdge(true);
            BumpSidebar(true);
        }), ["end"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.expand", "Expand", "Sidebar", Sync(() =>
        {
            sidebar.ExpandOrEnter();
            RebuildSidebar();
            revealSidebar = true;
        }), ["arrowright", "l"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.collapse", "Collapse", "Sidebar", Sync(() =>
        {
            sidebar.CollapseOrParent();
            RebuildSidebar();
            revealSidebar = true;
        }), ["arrowleft", "h"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.open", "Open", "Sidebar", async _ =>
        {
            if (sidebar.Cursor is { } node)
            {
                await OpenSidebarNodeAsync(node, false);
                if (node.Kind is not (SidebarNodeKind.Section or SidebarNodeKind.Category)) { pendingFocus = "list"; focusRequest++; }
            }
        }, ["enter", "space"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.openNewTab", "Open in new tab", "Sidebar", async _ =>
        {
            if (sidebar.Cursor is { } node) await OpenSidebarNodeAsync(node, true);
        }, ["mod+enter"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.edit", "Edit bookmark", "Sidebar", Sync(() =>
        {
            if (sidebar.Cursor?.Bookmark is { } b) OpenBookmarkDialog(null, existing: b);
            else if (sidebar.Cursor?.Mount is { } m) OpenRenameLocation(m);
        }), ["f2"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.remove", "Remove bookmark", "Sidebar", Sync(() =>
        {
            if (sidebar.Cursor?.Bookmark is { } b) ConfirmRemoveBookmark(b);
            else if (sidebar.Cursor?.Mount is { } m) ConfirmRemoveLocation(m);
        }), ["delete"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.moveUp", "Move bookmark up", "Sidebar", async _ =>
        {
            if (sidebar.Cursor?.Bookmark is { } b) await Bookmarks.MoveAsync(b.Id, -1);
        }, ["alt+arrowup"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.moveDown", "Move bookmark down", "Sidebar", async _ =>
        {
            if (sidebar.Cursor?.Bookmark is { } b) await Bookmarks.MoveAsync(b.Id, 1);
        }, ["alt+arrowdown"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.menu", "Actions", "Sidebar", _ => ShowSidebarMenuAsync(null), ["shift+f10", "contextmenu"], context: Ctx.Sidebar, palette: false);
        Add("sidebar.leave", "Back to file list", "Sidebar", _ => FocusRegionAsync("list"), ["escape"], context: Ctx.Sidebar, palette: false);

        // ---- Quick Look ----
        Add("quicklook.close", "Close Quick Look", "Quick Look", _ => CloseQuickLookAsync(), ["escape", "space"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.next", "Next file", "Quick Look", _ => QuickLookStepAsync(1), ["arrowdown", "arrowright", "j"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.previous", "Previous file", "Quick Look", _ => QuickLookStepAsync(-1), ["arrowup", "arrowleft", "k"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.find", "Find in file", "Quick Look", async _ =>
        {
            if (quickLookRef is not null) await quickLookRef.OpenFindAsync();
        }, ["mod+f"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.copy", "Copy text", "Quick Look", async _ =>
        {
            if (quickLookRef is not null) await quickLookRef.CopyTextAsync();
        }, ["mod+c"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.zoomIn", "Zoom in", "Quick Look", async _ =>
        {
            if (quickLookRef is not null) await quickLookRef.ZoomAsync(1);
        }, ["=", "+", "mod+="], context: Ctx.QuickLook, palette: false);
        Add("quicklook.zoomOut", "Zoom out", "Quick Look", async _ =>
        {
            if (quickLookRef is not null) await quickLookRef.ZoomAsync(-1);
        }, ["-", "mod+-"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.reveal", "Show in folder", "Quick Look", async _ =>
        {
            var e = quickLookEntry;
            await CloseQuickLookAsync();
            if (e is not null && Pane.Location.IsSearch) await RevealInFolderAsync(e);
        }, ["enter"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.properties", "Properties", "Quick Look", async _ =>
        {
            var e = quickLookEntry;
            await CloseQuickLookAsync();
            OpenProperties(e);
        }, ["f2", "alt+enter"], context: Ctx.QuickLook, palette: false);
        Add("quicklook.notepad", "Open a copy in Notepad", "Quick Look", _ => OpenInNotepadAsync(quickLookEntry), ["alt+n"], context: Ctx.QuickLook, palette: false);

        // ---- preview pane ----
        Add("preview.find", "Find in preview", "Preview", async _ =>
        {
            if (previewRef is not null) await previewRef.OpenFindAsync();
        }, ["mod+f"], context: Ctx.Preview, palette: false);
        Add("preview.copy", "Copy preview text", "Preview", async _ =>
        {
            if (previewRef is not null) await previewRef.CopyTextAsync();
        }, ["mod+c"], context: Ctx.Preview, palette: false);
        Add("preview.zoomIn", "Zoom in", "Preview", async _ =>
        {
            if (previewRef is not null) await previewRef.ZoomAsync(1);
        }, ["=", "+"], context: Ctx.Preview, palette: false);
        Add("preview.zoomOut", "Zoom out", "Preview", async _ =>
        {
            if (previewRef is not null) await previewRef.ZoomAsync(-1);
        }, ["-"], context: Ctx.Preview, palette: false);
        Add("preview.leave", "Back to file list", "Preview", _ => FocusRegionAsync("list"), ["escape"], context: Ctx.Preview, palette: false);

        // ---- focus ----
        Add("focus.next", "Focus next region", "Navigation", _ => CycleFocusAsync(1), ["f6"], inputs: true);
        Add("focus.previous", "Focus previous region", "Navigation", _ => CycleFocusAsync(-1), ["shift+f6"], inputs: true);
        Add("focus.sidebar", "Focus sidebar", "Navigation", async _ =>
        {
            if (!S.ShowSidebar) await UpdateSettingAsync(s => s.ShowSidebar = true);
            FocusAfterRender("sidebar");
        }, ["mod+shift+e"]);
        Add("focus.list", "Focus file list", "Navigation", _ => FocusRegionAsync("list"), ["mod+shift+l"], inputs: true);

        // ---- settings & data ----
        Add("settings.open", "Settings", "General", Sync(() => OpenSettings("appearance")), ["mod+,"], keywords: "preferences options configure");
        Add("settings.shortcuts", "Customize keyboard shortcuts", "General", Sync(() => OpenSettings("shortcuts")), keywords: "keybindings remap");
        Add("settings.vim", "Toggle Vim keys", "General", async _ =>
        {
            await UpdateSettingAsync(s => s.VimMode = !s.VimMode);
            await RefreshBindingsAsync();
            Toast(S.VimMode ? "Vim keys on: j/k move, h/l parent/open, gg/G ends, / filter, f quick open, b bookmarks." : "Vim keys off.");
        }, keywords: "hjkl");
        Add("history.clear", "Clear recent history", "Privacy", async _ =>
        {
            await History.ClearAsync();
            RebuildSidebar();
            Toast("Recent folders, files, searches and command history cleared.");
        });
        Add("data.privacy", "Privacy and stored data…", "Privacy", Sync(() => OpenSettings("privacy")), keywords: "clear delete storage");
        Add("help.compat", "Browser compatibility status", "Help", Sync(() => OpenHelp("compat")), keywords: "support features firefox safari");
        Add("help.about", "About File Explorer (read-only)", "Help", Sync(() => OpenHelp("about")), keywords: "privacy safety read only");
    }

    /// <summary>Recomputes key bindings (settings, Vim mode and dual-pane state affect them) and sends them to keys.js.</summary>
    private async Task RefreshBindingsAsync()
    {
        var commands = Commands.All.Where(c => c.Id != "pane.switch" || Tab.DualPane);
        bindings = Shortcuts.BuildBindings(commands, S.Shortcuts, isMac, S.VimMode);
        if (Interop.Ready) await Interop.SetBindingsAsync(bindings);
    }

    private string? ShortcutFor(string commandId)
    {
        var command = Commands.Find(commandId);
        if (command is null) return null;
        var keys = KeyboardShortcutService.KeysFor(command, S.Shortcuts, isMac);
        var custom = S.Shortcuts.ContainsKey(commandId);
        var first = keys.FirstOrDefault(k => S.VimMode || custom || !KeyboardShortcutService.IsVimCombo(KeyboardShortcutService.Normalize(k) ?? k));
        return first is null ? null : KeyboardShortcutService.Format(KeyboardShortcutService.ForPlatform(first, isMac) ?? first, isMac);
    }

    // ---- command implementations --------------------------------------------------------------

    private async Task UpdateSettingAsync(Action<ExplorerSettings> change, bool resort = false)
    {
        var sidebarBefore = S.ShowSidebar;
        var previewBefore = S.ShowPreview;
        await SettingsService.UpdateAsync(change);
        if (S.ShowSidebar != sidebarBefore || S.ShowPreview != previewBefore) resizersDirty = true;
        if (resort)
        {
            foreach (var pane in Tab.Panes) pane.SetSort(pane.Sort with { FoldersFirst = S.FoldersFirst }, S.ShowHidden, LocationText);
        }

        StateHasChanged();
    }

    private async Task TogglePreviewAsync()
    {
        await UpdateSettingAsync(s => s.ShowPreview = !s.ShowPreview);
        previewEntry = null;
        SchedulePreview();
    }

    private async Task ToggleHiddenAsync()
    {
        await UpdateSettingAsync(s => s.ShowHidden = !s.ShowHidden);
        foreach (var pane in tabs.SelectMany(t => t.Panes)) pane.Rebuild(S.ShowHidden, pane.Current?.Name, LocationText);
        RebuildSidebar();
        Toast(S.ShowHidden ? "Showing hidden files (names starting with a dot)." : "Hiding files whose names start with a dot.");
    }

    private async Task SetViewAsync(ViewMode mode)
    {
        Pane.ViewMode = mode;
        Pane.Touch();
        revealCursor = true;
        await UpdateSettingAsync(s => s.DefaultView = mode);
        SaveWorkspaceSoon();
        FocusAfterRender("list");
    }

    private async Task SwitchPaneAsync()
    {
        if (!Tab.DualPane)
        {
            await CycleFocusAsync(1);
            return;
        }

        ActivatePane(1 - Tab.ActivePaneIndex);
        FocusAfterRender("list");
    }

    private async Task CycleFocusAsync(int direction)
    {
        var info = await Interop.CycleRegionAsync(direction);
        if (info is { Name: "list", Pane: >= 0 } && info.Pane < Tab.Panes.Count) ActivatePane(info.Pane);
    }

    private async Task MoveAsync(int unused, int delta, bool extend)
    {
        if (Pane.ViewMode == ViewMode.Grid && fileViews[PaneIndex] is { } view) delta *= Math.Max(1, view.GridColumns);
        Pane.MoveBy(delta, extend);
        AfterCursorMove();
        await Task.CompletedTask;
    }

    private async Task HorizontalAsync(int direction, bool extend)
    {
        if (Pane.ViewMode == ViewMode.Grid)
        {
            Pane.MoveBy(direction, extend);
            AfterCursorMove();
            return;
        }

        if (extend) return;
        if (direction < 0)
        {
            await UpAsync();
            return;
        }

        if (Pane.Current is { IsDirectory: true }) await OpenAsync(Pane.Cursor);
    }

    private Task EdgeAsync(bool end, bool extend)
    {
        if (Pane.View.Count == 0) return Task.CompletedTask;
        Pane.MoveTo(end ? Pane.View.Count - 1 : 0, extend);
        AfterCursorMove();
        return Task.CompletedTask;
    }

    private async Task PageAsync(int direction, bool extend)
    {
        var rows = Math.Max(1, await PageRowsAsync() - 1);
        if (Pane.ViewMode == ViewMode.Grid && fileViews[PaneIndex] is { } view) rows *= Math.Max(1, view.GridColumns);
        Pane.MoveBy(direction * rows, extend);
        AfterCursorMove();
    }

    private void InvertSelection()
    {
        Pane.InvertSelection();
        SchedulePreview();
    }

    private async Task EscapeListAsync()
    {
        if (Pane.FilterText.Length > 0)
        {
            Pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
            searchText = "";
            revealCursor = true;
            return;
        }

        if (Pane.Search?.IsRunning == true)
        {
            FileSearchService.Cancel(Pane.Search);
            return;
        }

        if (Pane.SelectedCount > 1) Pane.ClearSelection();
        await Task.CompletedTask;
    }

    private void SidebarMove(int delta)
    {
        sidebar.Move(delta);
        BumpSidebar(reveal: true);
    }

    private async Task OpenPinnedAsync(int slot)
    {
        var pinned = Bookmarks.Pinned;
        if (slot <= pinned.Count) await OpenBookmarkAsync(pinned[slot - 1]);
    }

    private async Task CopyAsync(IEnumerable<string> lines, string what)
    {
        var list = lines.ToList();
        if (list.Count == 0) return;
        var ok = await Interop.CopyTextAsync(string.Join('\n', list));
        Toast(ok ? (list.Count == 1 ? $"Copied {what}: {list[0]}" : $"Copied {list.Count} {what}s.") : "The browser did not allow copying to the clipboard.", warn: !ok);
    }

    private async Task DownloadAsync()
    {
        var files = Selection().Where(e => !e.IsDirectory).ToList();
        if (files.Count > 20)
        {
            Toast("Select 20 files or fewer to download copies.", warn: true);
            return;
        }

        foreach (var f in files)
        {
            if (!await Fs.DownloadAsync(f.RootId, f.Path)) Toast($"Could not read “{f.Name}” to download it.", warn: true);
        }
    }

    private async Task OpenInNotepadAsync(FileEntry? e)
    {
        if (e is null || e.IsDirectory || IsLocationEntry(e)) return;
        if (!FileKinds.IsText(e.Extension, e.Name))
        {
            Toast("Only text files can be opened in Notepad.", warn: true);
            return;
        }

        try
        {
            var file = await Fs.FileForTransferAsync(e.RootId, e.Path);
            var opened = await Interop.OpenInNotepadAsync(file);
            await file.DisposeAsync();
            Toast(opened ? $"Opened a copy of “{e.Name}” in Notepad. Edits there never change the original." : "The browser blocked opening a new window.", warn: !opened);
        }
        catch (Microsoft.JSInterop.JSException ex)
        {
            Toast("Could not open in Notepad: " + ex.Message, warn: true);
        }
    }

    private async Task AddLocationAsync()
    {
        if (!Fs.Capabilities.DirectoryPicker)
        {
            OpenDialog("snapshot-info");
            return;
        }

        var (mount, result) = await Mounts.AddDirectoryAsync();
        if (result.Status == "cancelled") return;
        if (mount is null)
        {
            Toast(result.Message ?? "The folder could not be added.", warn: true);
            return;
        }

        if (!result.Persisted) Toast("This folder works now but couldn't be remembered for next time (browser storage unavailable).", warn: true);
        Toast(result.Existing ? $"“{mount.DisplayName}” is already added." : $"Added “{mount.DisplayName}” with read-only access.");
        if (!result.Existing) AutoIndex(mount);
        await GoAsync(Pane, PaneLocation.Folder(mount.Id, ""));
        FocusAfterRender("list");
    }

    private async Task AddSnapshotAsync()
    {
        var (mount, result) = await Mounts.AddSnapshotAsync();
        if (result.Status == "cancelled") return;
        if (mount is null)
        {
            Toast(result.Message ?? "No folder was selected.", warn: true);
            return;
        }

        Toast($"Added a snapshot of “{mount.DisplayName}”. It shows the folder as it was when selected and is not updated.");
        AutoIndex(mount);
        await GoAsync(Pane, PaneLocation.Folder(mount.Id, ""));
        FocusAfterRender("list");
    }

    private async Task ReconnectAsync(string rootId)
    {
        var mount = Mounts.Find(rootId);
        if (mount is null) return;
        if (mount.Kind == MountKind.Snapshot)
        {
            Toast("Snapshots can't be reconnected after a reload; add the folder again.", warn: true);
            return;
        }

        var status = await Mounts.ReconnectAsync(rootId);
        if (status == MountStatus.Connected)
        {
            Nav.Invalidate(rootId);
            sidebar.InvalidateChildren(rootId);
            foreach (var pane in tabs.SelectMany(t => t.Panes).Where(p => p.Location.RootId == rootId && !p.Location.IsSearch))
            {
                await Nav.RefreshAsync(pane);
            }

            RebuildSidebar();
            Toast($"Reconnected “{mount.DisplayName}”.");
        }
        else if (status == MountStatus.Unavailable)
        {
            Toast($"“{mount.DisplayName}” can't be found — it may have been moved, renamed or deleted. Use Relocate to pick it again.", warn: true);
        }
        else
        {
            Toast("Read access was not granted.", warn: true);
        }
    }

    private async Task ReconnectAllAsync()
    {
        foreach (var m in Mounts.All.Where(m => m.Status == MountStatus.NeedsPermission).ToList()) await ReconnectAsync(m.Id);
    }

    private async Task BookmarkCurrentFolderAsync()
    {
        var loc = Pane.Location;
        if (loc.IsSearch)
        {
            OpenBookmarkDialog(null, search: true);
            return;
        }

        var existing = Bookmarks.FindLocation(loc.RootId, loc.Path, BookmarkType.Folder);
        if (existing is not null)
        {
            OpenBookmarkDialog(null, existing: existing);
            return;
        }

        var b = await Bookmarks.AddAsync(new Bookmark
        {
            Name = loc.Path.Length == 0 ? RootName(loc.RootId) : EntryPath.Name(loc.Path),
            RootId = loc.RootId,
            Path = loc.Path,
            Type = BookmarkType.Folder,
            Icon = "star",
            // Folder favourites take the next free Alt+1…9 slot (unpinned once all nine are used).
            Pinned = true,
        });
        var slot = Bookmarks.Pinned.ToList().FindIndex(x => x.Id == b.Id) + 1;
        var reach = slot > 0 ? $" Open it with {ShortcutFor($"bookmark.pinned{slot}")}." : "";
        Toast(Bookmarks.LastSaveFailed ? $"Bookmarked “{b.Name}” for this session (browser storage unavailable)." : $"Bookmarked “{b.Name}”.{reach} Press {ShortcutFor("bookmark.toggle")} again to edit it.",
            warn: Bookmarks.LastSaveFailed);
    }

    /// <summary>Indexes a newly added location when the setting allows (names, sizes, dates only).</summary>
    private void AutoIndex(MountedLocation mount)
    {
        if (S.IndexNewLocations && mount.IsAvailable && !Index.HasIndex(mount.Id)) StartIndex(mount.Id);
    }

    private void StartIndex(string rootId, bool quiet = false)
    {
        var mount = Mounts.Find(rootId);
        if (mount is null || !mount.IsAvailable)
        {
            if (!quiet) Toast("Reconnect this location before indexing it.", warn: true);
            return;
        }

        var progress = Index.StartBuild(rootId, new IndexBuildOptions
        {
            Exclusions = S.IndexExclusions,
            BatchSize = S.IndexBatchSize,
            Concurrency = S.SearchConcurrency,
        });
        if (!quiet) Toast($"Indexing “{mount.DisplayName}” (names, sizes and dates only — no file contents).");
        _ = InvokeAsync(async () =>
        {
            await progress.Completion;
            if (progress.Cancelled) Toast($"Indexing “{mount.DisplayName}” cancelled; the previous index (if any) is kept.");
            else if (progress.Failed) Toast($"Indexing “{mount.DisplayName}” failed: {progress.Message}", warn: true);
            else if (!quiet) Toast($"Indexed {progress.Entries:N0} entries in “{mount.DisplayName}”" + (progress.Errors > 0 ? $" ({progress.Errors:N0} folders unreadable)." : "."));
            StateHasChanged();
        });
    }

    private async Task RunPresetSearchAsync(string query, SortColumn sort, bool descending, string title)
    {
        var loc = Pane.Location;
        Pane.Sort = new SortSpec(sort, descending, false);
        Pane.Search = null;
        await GoAsync(Pane, PaneLocation.Search(query, SearchScope.Subtree, loc.RootId, loc.Path, $"{title} in {(loc.Path.Length > 0 ? EntryPath.Name(loc.Path) : RootName(loc.RootId))}"));
        FocusAfterRender("list");
    }
}
