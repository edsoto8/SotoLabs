using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;
using MenuItem = SotoLabs.Explorer.Components.ContextMenu.MenuItem;

namespace SotoLabs.Explorer.Pages;

/// <summary>Quick Look, context menus and every dialog (properties, bookmarks, settings, help, locations, analysis).</summary>
public partial class ExplorerPage
{
    // ---- Quick Look ----------------------------------------------------------------------------

    private bool quickLook;
    private FileEntry? quickLookEntry;

    private async Task ShowQuickLookAsync()
    {
        var e = Pane.Current;
        if (e is null || IsLocationEntry(e)) return;
        await Interop.SaveFocusAsync();
        quickLook = true;
        quickLookEntry = e;
        if (!e.IsDirectory) History.PreviewFile(e.RootId, e.Path);
        StateHasChanged();
        await Task.Yield();
        if (quickLookRef is not null) await quickLookRef.FocusAsync();
    }

    private async Task ToggleQuickLookAsync()
    {
        if (quickLook) await CloseQuickLookAsync();
        else await ShowQuickLookAsync();
    }

    private async Task CloseQuickLookAsync(bool restoreFocus = true)
    {
        if (!quickLook) return;
        quickLook = false;
        quickLookEntry = null;
        StateHasChanged();
        if (restoreFocus)
        {
            revealCursor = true;
            FocusAfterRender("list");
        }

        await Task.CompletedTask;
    }

    private async Task QuickLookStepAsync(int delta)
    {
        Pane.MoveBy(delta, extend: false);
        AfterCursorMove();
        quickLookEntry = Pane.Current is { } c && !IsLocationEntry(c) ? c : quickLookEntry;
        if (quickLookEntry is { IsDirectory: false } f) History.PreviewFile(f.RootId, f.Path);
        await Task.CompletedTask;
    }

    // ---- context menus -------------------------------------------------------------------------

    private IReadOnlyList<MenuItem>? menuItems;
    private double menuX;
    private double menuY;
    private string menuLabel = "Actions";

    private async Task ShowMenuAsync(IReadOnlyList<MenuItem> items, double x, double y, string label)
    {
        await Interop.SaveFocusAsync();
        menuItems = items;
        menuX = x;
        menuY = y;
        menuLabel = label;
        StateHasChanged();
    }

    private async Task CloseMenuAsync()
    {
        menuItems = null;
        StateHasChanged();
        await Task.Yield();
        await Interop.RestoreFocusAsync();
    }

    private async Task OnMenuSelectAsync(MenuItem item)
    {
        menuItems = null;
        StateHasChanged();
        await Task.Yield();
        await Interop.RestoreFocusAsync();
        if (item.Action is not null) await item.Action();
        else if (item.Command is not null) await Commands.ExecuteAsync(item.Command, CommandInvocation.Button);
        StateHasChanged();
    }

    private MenuItem Cmd(string id, string? label = null)
    {
        var c = Commands.Find(id)!;
        return new MenuItem(label ?? c.Title, id, ShortcutFor(id), !c.Available);
    }

    private async Task OnRowContextMenuAsync(int paneIndex, FileView.RowContextMenu menu)
    {
        ActivatePane(paneIndex);
        var pane = Tab.Panes[paneIndex];
        if (menu.Index >= 0 && menu.Index < pane.View.Count && !pane.IsSelected(pane.View[menu.Index])) pane.MoveTo(menu.Index, extend: false);
        AfterCursorMove();
        await ShowListMenuAsync(menu);
    }

    private async Task ShowListMenuAsync(FileView.RowContextMenu? at)
    {
        var e = Pane.Current;
        var items = new List<MenuItem>();
        if (e is not null && IsLocationEntry(e))
        {
            var m = Mounts.Find(e.RootId);
            items.Add(new MenuItem("Open", Action: () => OpenAsync(Pane.Cursor), Shortcut: "Enter"));
            items.Add(new MenuItem("Open in new tab", Action: () => OpenAsync(Pane.Cursor, newTab: true), Shortcut: ShortcutFor("list.openNewTab")));
            if (m is not null) items.AddRange(LocationMenuItems(m));
        }
        else if (e is not null)
        {
            if (e.IsDirectory)
            {
                items.Add(new MenuItem("Open", Action: () => OpenAsync(Pane.Cursor), Shortcut: "Enter"));
                items.Add(Cmd("list.openNewTab"));
                if (Tab.DualPane) items.Add(new MenuItem("Open in other pane", Action: () => GoAsync(Tab.Panes[1 - PaneIndex], PaneLocation.Folder(e.RootId, e.Path))));
            }
            else
            {
                items.Add(Cmd("file.quickLook"));
                if (Pane.Location.IsSearch) items.Add(Cmd("file.reveal"));
                if (FileKinds.IsText(e.Extension, e.Name)) items.Add(Cmd("file.notepad"));
                items.Add(Cmd("file.download"));
            }

            items.Add(MenuItem.Sep);
            items.Add(Cmd("bookmark.selected", "Bookmark…"));
            if (e.IsDirectory) items.Add(new MenuItem("Analyze folder…", Action: async () =>
            {
                await GoAsync(Pane, PaneLocation.Folder(e.RootId, e.Path));
                await StartAnalysisAsync();
            }));
            items.Add(MenuItem.Sep);
            items.Add(Cmd("file.copyName"));
            items.Add(Cmd("file.copyPath"));
            items.Add(Cmd("file.copyNameNoExt"));
            items.Add(MenuItem.Sep);
            items.Add(Cmd("file.properties"));
        }
        else
        {
            items.Add(Cmd("nav.refresh"));
            if (HasFolder)
            {
                items.Add(Cmd("bookmark.toggle"));
                items.Add(Cmd("analyze.folder"));
                items.Add(Cmd("file.copyFolderPath"));
            }

            items.Add(Cmd("location.add"));
        }

        var (x, y) = at is null ? (320.0, 180.0) : (at.X, at.Y);
        await ShowMenuAsync(items, x, y, e?.Name ?? "Folder");
    }

    private IEnumerable<MenuItem> LocationMenuItems(MountedLocation m)
    {
        yield return MenuItem.Sep;
        if (!m.IsAvailable && m.Kind == MountKind.Handle) yield return new MenuItem("Reconnect", Action: () => ReconnectAsync(m.Id));
        if (m.Kind == MountKind.Handle) yield return new MenuItem("Relocate…", Action: () => RelocateAsync(m));
        yield return new MenuItem("Rename…", Action: () =>
        {
            OpenRenameLocation(m);
            return Task.CompletedTask;
        });
        if (Index.IsBuilding(m.Id)) yield return new MenuItem("Cancel indexing", Action: () =>
        {
            Index.CancelBuild(m.Id);
            return Task.CompletedTask;
        });
        else yield return new MenuItem(Index.HasIndex(m.Id) ? "Rebuild search index" : "Build search index", Action: () =>
        {
            StartIndex(m.Id);
            return Task.CompletedTask;
        }, Disabled: !m.IsAvailable);
        yield return MenuItem.Sep;
        yield return new MenuItem("Remove location…", Action: () =>
        {
            ConfirmRemoveLocation(m);
            return Task.CompletedTask;
        });
    }

    private async Task OnSidebarContextMenuAsync(Sidebar.NodeContextMenu menu)
    {
        sidebar.CursorKey = menu.Node.Key;
        BumpSidebar();
        await ShowSidebarMenuAsync(menu);
    }

    private async Task ShowSidebarMenuAsync(Sidebar.NodeContextMenu? at)
    {
        var node = sidebar.Cursor;
        if (node is null) return;
        var items = new List<MenuItem>();
        if (node.Kind is not (SidebarNodeKind.Section or SidebarNodeKind.Category or SidebarNodeKind.Placeholder))
        {
            items.Add(new MenuItem("Open", Action: () => OpenSidebarNodeAsync(node, false), Shortcut: "Enter"));
            items.Add(new MenuItem("Open in new tab", Action: () => OpenSidebarNodeAsync(node, true), Shortcut: ShortcutFor("list.openNewTab")));
        }

        if (node.Bookmark is { } b)
        {
            items.Add(MenuItem.Sep);
            items.Add(new MenuItem("Edit…", Shortcut: "F2", Action: () =>
            {
                OpenBookmarkDialog(null, existing: b);
                return Task.CompletedTask;
            }));
            items.Add(new MenuItem(b.Pinned ? "Unpin" : "Pin (Alt+number)", Action: async () =>
            {
                if (!await Bookmarks.SetPinnedAsync(b.Id, !b.Pinned)) Toast($"Up to {BookmarkService.MaxPinned} favorites can be pinned.", warn: true);
            }));
            items.Add(new MenuItem("Move up", Shortcut: KeyboardShortcutService.Format("alt+arrowup", isMac), Action: () => Bookmarks.MoveAsync(b.Id, -1)));
            items.Add(new MenuItem("Move down", Shortcut: KeyboardShortcutService.Format("alt+arrowdown", isMac), Action: () => Bookmarks.MoveAsync(b.Id, 1)));
            if (b.Type == BookmarkType.Folder)
            {
                var isStartup = S.StartupBookmarkId == b.Id;
                items.Add(new MenuItem(isStartup ? "Don't open at startup" : "Open at startup", Action: () => UpdateSettingAsync(s => s.StartupBookmarkId = isStartup ? null : b.Id)));
            }

            items.Add(MenuItem.Sep);
            items.Add(new MenuItem("Remove bookmark…", Shortcut: "Delete", Action: () =>
            {
                ConfirmRemoveBookmark(b);
                return Task.CompletedTask;
            }));
        }
        else if (node.Mount is { } m)
        {
            items.AddRange(LocationMenuItems(m));
        }
        else if (node.Kind is SidebarNodeKind.Folder or SidebarNodeKind.Recent)
        {
            items.Add(MenuItem.Sep);
            items.Add(new MenuItem("Bookmark", Action: async () =>
            {
                if (Bookmarks.FindLocation(node.RootId, node.Path, BookmarkType.Folder) is null)
                {
                    await Bookmarks.AddAsync(new Bookmark { Name = node.Path.Length == 0 ? RootName(node.RootId) : EntryPath.Name(node.Path), RootId = node.RootId, Path = node.Path, Type = BookmarkType.Folder, Icon = "star" });
                    Toast("Bookmarked.");
                }
            }));
            items.Add(new MenuItem("Copy path", Action: () => CopyAsync([EntryPath.Display(RootName(node.RootId), node.Path)], "path")));
        }
        else if (node.Kind is SidebarNodeKind.Section or SidebarNodeKind.Category)
        {
            items.Add(new MenuItem(node.Expanded ? "Collapse" : "Expand", Action: () =>
            {
                sidebar.Toggle(node);
                RebuildSidebar();
                return Task.CompletedTask;
            }));
            if (node.Key == "s:locations")
            {
                items.Add(Cmd("location.add"));
                items.Add(Cmd("location.manage"));
            }
        }

        if (items.Count == 0) return;
        var (x, y) = at is null ? (Math.Min(S.SidebarWidth - 20, 200.0), 160.0) : (at.X, at.Y);
        await ShowMenuAsync(items, x, y, node.Label);
    }

    // ---- dialogs -------------------------------------------------------------------------------

    private string? dialog;

    private void OpenDialog(string name)
    {
        if (dialog is null) _ = Interop.SaveFocusAsync();
        quickLook = false;
        dialog = name;
        StateHasChanged();
    }

    private async Task CloseDialogAsync()
    {
        if (dialog == "analysis") AnalysisCancel();
        dialog = null;
        captureFor = null;
        StateHasChanged();
        await Task.Yield();
        if (!await Interop.RestoreFocusAsync()) await FocusRegionAsync("list");
    }

    // Properties

    private FileEntry? propertiesEntry;

    private void OpenProperties(FileEntry? e)
    {
        if (e is null) return;
        propertiesEntry = e;
        OpenDialog("properties");
    }

    // Help

    private string helpSection = "shortcuts";

    private void OpenHelp(string section)
    {
        helpSection = section;
        OpenDialog("help");
    }

    // Settings

    private string settingsSection = "appearance";

    private void OpenSettings(string section)
    {
        settingsSection = section;
        exclusionsText = string.Join("\n", S.IndexExclusions);
        OpenDialog("settings");
        _ = LoadStorageEstimateAsync();
    }

    private string exclusionsText = "";
    private StorageEstimate? storageEstimate;

    private async Task LoadStorageEstimateAsync()
    {
        try
        {
            storageEstimate = await Store.EstimateAsync();
            StateHasChanged();
        }
        catch (Microsoft.JSInterop.JSException)
        {
        }
    }

    private async Task SaveSettingsAsync()
    {
        S.Normalize();
        await SettingsService.UpdateAsync(_ => { });
        resizersDirty = true;
        foreach (var pane in Tab.Panes) pane.Touch();
        StateHasChanged();
    }

    private async Task SaveExclusionsAsync()
    {
        S.IndexExclusions = exclusionsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await SaveSettingsAsync();
    }

    private async Task ResetSettingsAsync()
    {
        await SettingsService.ResetAsync();
        exclusionsText = string.Join("\n", S.IndexExclusions);
        await RefreshBindingsAsync();
        resizersDirty = true;
        Toast("Settings reset to defaults.");
    }

    private async Task ToggleColumnAsync(ColumnSetting column)
    {
        if (column.Column == ListColumn.Name) return;
        column.Visible = !column.Visible;
        await SaveSettingsAsync();
    }

    private async Task MoveColumnAsync(ColumnSetting column, int delta)
    {
        var i = S.Columns.IndexOf(column);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= S.Columns.Count) return;
        (S.Columns[i], S.Columns[j]) = (S.Columns[j], S.Columns[i]);
        await SaveSettingsAsync();
    }

    // Shortcut editor

    private string shortcutFilter = "";
    private string? captureFor;
    private bool captureAppend;
    private string? captured;

    private void BeginCapture(string commandId, bool append)
    {
        captureFor = commandId;
        captureAppend = append;
        captured = null;
    }

    private void OnCaptureKey(KeyboardEventArgs e)
    {
        if (captureFor is null) return;
        if (e.Key == "Escape" && captured is null)
        {
            captureFor = null;
            return;
        }

        var combo = KeyboardShortcutService.FromKeyEvent(e.Key, e.Code, e.CtrlKey, e.AltKey, e.ShiftKey, e.MetaKey, isMac);
        if (combo is null) return;
        captured = combo;
    }

    private IReadOnlyList<string> CapturedConflicts()
    {
        if (captureFor is null || captured is null) return [];
        var command = Commands.Find(captureFor);
        if (command is null) return [];
        return Shortcuts.ConflictsWith(bindings, KeyboardShortcutService.ForPlatform(captured, isMac) ?? captured, command.Context, captureFor)
            .Select(id => Commands.Find(id)?.Title ?? id).ToList();
    }

    private async Task AssignCapturedAsync()
    {
        if (captureFor is null || captured is null) return;
        var command = Commands.Find(captureFor)!;
        var keys = captureAppend ? KeyboardShortcutService.KeysFor(command, S.Shortcuts, isMac).ToList() : [];
        if (!keys.Contains(captured)) keys.Add(captured);
        S.Shortcuts[captureFor] = keys;
        captureFor = null;
        captured = null;
        await SettingsService.UpdateAsync(_ => { });
        await RefreshBindingsAsync();
    }

    private async Task ResetShortcutAsync(string commandId)
    {
        S.Shortcuts.Remove(commandId);
        await SettingsService.UpdateAsync(_ => { });
        await RefreshBindingsAsync();
    }

    private async Task ClearShortcutAsync(string commandId)
    {
        S.Shortcuts[commandId] = [];
        await SettingsService.UpdateAsync(_ => { });
        await RefreshBindingsAsync();
    }

    private async Task ResetAllShortcutsAsync()
    {
        S.Shortcuts.Clear();
        await SettingsService.UpdateAsync(_ => { });
        await RefreshBindingsAsync();
        Toast("All shortcuts reset to defaults.");
    }

    private IEnumerable<string> DisplayKeys(ExplorerCommand c)
    {
        var custom = S.Shortcuts.ContainsKey(c.Id);
        foreach (var k in KeyboardShortcutService.KeysFor(c, S.Shortcuts, isMac))
        {
            var n = KeyboardShortcutService.Normalize(k);
            if (n is null) continue;
            if (c.Vim && !S.VimMode) continue;
            if (!S.VimMode && !custom && KeyboardShortcutService.IsVimCombo(n)) continue;
            yield return KeyboardShortcutService.Format(KeyboardShortcutService.ForPlatform(n, isMac) ?? n, isMac);
        }
    }

    private IEnumerable<string> VimKeys(ExplorerCommand c) =>
        KeyboardShortcutService.KeysFor(c, S.Shortcuts, isMac).Select(KeyboardShortcutService.Normalize).OfType<string>()
            .Where(KeyboardShortcutService.IsVimCombo).Select(k => KeyboardShortcutService.Format(k, isMac));

    // Privacy actions

    private async Task ClearIndexesAsync()
    {
        await Index.ClearAllAsync();
        QuickOpen.Reset();
        Toast("All search indexes deleted.");
    }

    private async Task ClearBookmarksAsync()
    {
        await Bookmarks.ClearAsync();
        await UpdateSettingAsync(s => s.StartupBookmarkId = null);
        Toast("All bookmarks removed. Your files were not touched.");
    }

    private void ConfirmClearEverything()
    {
        OpenConfirm(new ConfirmState("Clear all File Explorer data?",
            "This forgets every location, bookmark, search index, history entry, tab and setting stored by File Explorer in this browser. Your files and folders are not affected.",
            "Clear everything", async _ =>
            {
                foreach (var pane in tabs.SelectMany(t => t.Panes))
                {
                    Nav.Cancel(pane);
                    FileSearchService.Cancel(pane.Search);
                }

                await Index.ClearAllAsync();
                await Bookmarks.ClearAsync();
                await History.ClearAsync();
                await Workspace.ClearAsync();
                await Fs.ForgetAllAsync();
                Mounts.Reset();
                Nav.InvalidateAll();
                await SettingsService.ResetAsync();
                tabs.Clear();
                tabs.Add(new ExplorerTab());
                activeTab = 0;
                closedTabs.Clear();
                await GoAsync(Pane, PaneLocation.None, NavigationKind.Replace);
                await RefreshBindingsAsync();
                Toast("All File Explorer data cleared.");
            }));
    }

    // Confirmation

    private sealed record ConfirmState(string Title, string Message, string ConfirmLabel, Func<bool[], Task> OnConfirm,
        string[]? Options = null, bool[]? Defaults = null);

    private ConfirmState? confirm;
    private bool[] confirmChecks = [];

    private void OpenConfirm(ConfirmState state)
    {
        confirm = state;
        confirmChecks = state.Defaults?.ToArray() ?? new bool[state.Options?.Length ?? 0];
        OpenDialog("confirm");
    }

    private async Task RunConfirmAsync()
    {
        var state = confirm;
        var checks = confirmChecks;
        confirm = null;
        await CloseDialogAsync();
        if (state is not null) await state.OnConfirm(checks);
        StateHasChanged();
    }

    private void ConfirmRemoveBookmark(Bookmark b) =>
        OpenConfirm(new ConfirmState("Remove bookmark?", $"Remove the bookmark “{b.Name}”? Only the bookmark is removed — the {(b.Type == BookmarkType.File ? "file" : "folder")} itself is not affected.",
            "Remove bookmark", async _ =>
            {
                await Bookmarks.RemoveAsync(b.Id);
                if (S.StartupBookmarkId == b.Id) await UpdateSettingAsync(s => s.StartupBookmarkId = null);
                Toast($"Removed bookmark “{b.Name}”.");
            }));

    private void ConfirmRemoveLocation(MountedLocation m)
    {
        var bookmarkCount = Bookmarks.All.Count(b => b.RootId == m.Id);
        var options = new List<string> { "Also delete its search index and recent history" };
        if (bookmarkCount > 0) options.Add($"Also remove its {bookmarkCount} bookmark{(bookmarkCount == 1 ? "" : "s")}");
        OpenConfirm(new ConfirmState($"Remove “{m.DisplayName}”?",
            "File Explorer will stop showing this location and forget its access. The folder and its files are not modified or deleted.",
            "Remove location", checks => RemoveLocationAsync(m, checks[0], checks.Length > 1 && checks[1]),
            [.. options], [true, false]));
    }

    private async Task RemoveLocationAsync(MountedLocation m, bool removeData, bool removeBookmarks)
    {
        foreach (var tab in tabs)
        {
            foreach (var pane in tab.Panes)
            {
                pane.History.RemoveRoot(m.Id);
                if (pane.Location.RootId == m.Id)
                {
                    FileSearchService.Cancel(pane.Search);
                    await Nav.NavigateAsync(pane, PaneLocation.None, NavigationKind.Replace);
                }
            }
        }

        Index.CancelBuild(m.Id);
        if (removeData)
        {
            await Index.RemoveAsync(m.Id);
            History.RemoveRoot(m.Id);
        }

        if (removeBookmarks)
        {
            foreach (var b in Bookmarks.All.Where(b => b.RootId == m.Id).ToList()) await Bookmarks.RemoveAsync(b.Id);
        }

        Nav.Invalidate(m.Id);
        sidebar.InvalidateChildren(m.Id);
        await Mounts.RemoveAsync(m.Id);
        QuickOpen.Reset();
        RefreshLocationsViews();
        SaveWorkspaceSoon();
        Toast($"Removed “{m.DisplayName}” from File Explorer. The folder itself was not changed.");
    }

    private async Task RelocateAsync(MountedLocation m)
    {
        var result = await Mounts.RelocateAsync(m.Id);
        if (result.Status == "cancelled") return;
        if (!result.Ok)
        {
            Toast(result.Message ?? "Could not relocate.", warn: true);
            return;
        }

        Nav.Invalidate(m.Id);
        sidebar.InvalidateChildren(m.Id);
        foreach (var pane in tabs.SelectMany(t => t.Panes).Where(p => p.Location.RootId == m.Id && !p.Location.IsSearch)) await Nav.RefreshAsync(pane);
        RebuildSidebar();
        Toast($"“{m.DisplayName}” now points to the folder you picked. Bookmarks keep working if the relative paths still exist.");
    }

    // Rename location

    private MountedLocation? renameMount;
    private string renameText = "";

    private void OpenRenameLocation(MountedLocation m)
    {
        renameMount = m;
        renameText = m.DisplayName;
        OpenDialog("rename-location");
    }

    private async Task SaveRenameAsync()
    {
        if (renameMount is not null) await Mounts.RenameAsync(renameMount.Id, renameText);
        RefreshLocationsViews();
        await CloseDialogAsync();
    }

    // Bookmark edit

    private Bookmark? bookmarkDraft;
    private bool bookmarkIsNew;
    private bool bookmarkStartup;

    private void OpenBookmarkDialog(FileEntry? entry, Bookmark? existing = null, bool search = false)
    {
        if (existing is not null)
        {
            bookmarkDraft = existing.Clone();
            bookmarkIsNew = false;
        }
        else if (search && Pane.Location.IsSearch)
        {
            var loc = Pane.Location;
            bookmarkDraft = new Bookmark
            {
                Name = loc.Title ?? loc.Query ?? "Search",
                Type = BookmarkType.Search,
                RootId = loc.Scope == SearchScope.AllLocations ? "" : loc.RootId,
                Path = loc.Scope == SearchScope.AllLocations ? "" : loc.Path,
                Query = loc.Query,
                Scope = loc.Scope,
                SortBy = Pane.Sort.Column,
                SortDescending = Pane.Sort.Descending,
                Icon = "search",
            };
            bookmarkIsNew = true;
        }
        else if (entry is not null && !IsLocationEntry(entry))
        {
            var found = Bookmarks.FindLocation(entry.RootId, entry.Path, entry.IsDirectory ? BookmarkType.Folder : BookmarkType.File);
            bookmarkDraft = found?.Clone() ?? new Bookmark
            {
                Name = entry.Name,
                RootId = entry.RootId,
                Path = entry.Path,
                Type = entry.IsDirectory ? BookmarkType.Folder : BookmarkType.File,
                Icon = "star",
            };
            bookmarkIsNew = found is null;
        }
        else if (entry is not null)
        {
            bookmarkDraft = new Bookmark { Name = entry.Name, RootId = entry.RootId, Path = "", Type = BookmarkType.Folder, Icon = "star" };
            bookmarkIsNew = Bookmarks.FindLocation(entry.RootId, "", BookmarkType.Folder) is null;
        }
        else
        {
            return;
        }

        bookmarkStartup = !bookmarkIsNew && S.StartupBookmarkId == bookmarkDraft.Id;
        OpenDialog("bookmark");
    }

    private async Task SaveBookmarkAsync()
    {
        var draft = bookmarkDraft;
        if (draft is null) return;
        draft.Name = string.IsNullOrWhiteSpace(draft.Name) ? "Bookmark" : draft.Name.Trim();
        draft.Category = string.IsNullOrWhiteSpace(draft.Category) ? null : draft.Category.Trim();
        var wantPinned = draft.Pinned;
        Bookmark saved;
        if (bookmarkIsNew)
        {
            draft.Pinned = false;
            saved = await Bookmarks.AddAsync(draft);
        }
        else
        {
            var current = Bookmarks.Find(draft.Id);
            draft.Pinned = current?.Pinned ?? false;
            await Bookmarks.UpdateAsync(draft);
            saved = draft;
        }

        if (wantPinned != saved.Pinned && !await Bookmarks.SetPinnedAsync(saved.Id, wantPinned))
        {
            Toast($"Up to {BookmarkService.MaxPinned} favorites can be pinned; unpin one first.", warn: true);
        }

        if (saved.Type == BookmarkType.Folder)
        {
            if (bookmarkStartup && S.StartupBookmarkId != saved.Id) await UpdateSettingAsync(s => s.StartupBookmarkId = saved.Id);
            else if (!bookmarkStartup && S.StartupBookmarkId == saved.Id) await UpdateSettingAsync(s => s.StartupBookmarkId = null);
        }

        await CloseDialogAsync();
        Toast(bookmarkIsNew ? $"Bookmarked “{saved.Name}”." : $"Saved “{saved.Name}”.", warn: Bookmarks.LastSaveFailed);
    }

    // Bookmark manager

    private string bookmarkFilter = "";
    private int bookmarkCursor;

    private void OpenBookmarkManager()
    {
        bookmarkFilter = "";
        bookmarkCursor = 0;
        OpenDialog("bookmarks");
    }

    private IReadOnlyList<Bookmark> ManagedBookmarks() =>
        bookmarkFilter.Length > 0 ? Bookmarks.Search(bookmarkFilter) : Bookmarks.All.OrderByDescending(b => b.Pinned).ThenBy(b => b.Order).ToList();

    private async Task OnBookmarkListKeyAsync(KeyboardEventArgs e)
    {
        var list = ManagedBookmarks();
        if (list.Count == 0) return;
        bookmarkCursor = Math.Clamp(bookmarkCursor, 0, list.Count - 1);
        var b = list[bookmarkCursor];
        switch (e.Key)
        {
            case "ArrowDown" when e.AltKey:
                await Bookmarks.MoveAsync(b.Id, 1);
                bookmarkCursor = ManagedBookmarks().ToList().FindIndex(x => x.Id == b.Id);
                break;
            case "ArrowUp" when e.AltKey:
                await Bookmarks.MoveAsync(b.Id, -1);
                bookmarkCursor = ManagedBookmarks().ToList().FindIndex(x => x.Id == b.Id);
                break;
            case "ArrowDown":
                bookmarkCursor = Math.Min(list.Count - 1, bookmarkCursor + 1);
                break;
            case "ArrowUp":
                bookmarkCursor = Math.Max(0, bookmarkCursor - 1);
                break;
            case "Home":
                bookmarkCursor = 0;
                break;
            case "End":
                bookmarkCursor = list.Count - 1;
                break;
            case "Enter":
                await CloseDialogAsync();
                await OpenBookmarkAsync(b);
                break;
            case "F2" or "e":
                OpenBookmarkDialog(null, existing: b);
                break;
            case "Delete":
                ConfirmRemoveBookmark(b);
                break;
            case "p":
                if (!await Bookmarks.SetPinnedAsync(b.Id, !b.Pinned)) Toast($"Up to {BookmarkService.MaxPinned} favorites can be pinned.", warn: true);
                break;
        }
    }

    // Analysis

    private AnalysisRun? analysis;

    private async Task StartAnalysisAsync()
    {
        if (!HasFolder) return;
        AnalysisCancel();
        analysis = Analysis.Start(Pane.Location.RootId, Pane.Location.Path, S.IndexExclusions, S.SearchConcurrency);
        var run = analysis;
        run.Changed += () =>
        {
            if (analysis == run) QueueRender();
        };
        OpenDialog("analysis");
        await Task.CompletedTask;
    }

    private void AnalysisCancel()
    {
        if (analysis?.IsRunning == true) DirectoryAnalysisService.Cancel(analysis);
    }

    private async Task RevealAnalysisItemAsync(string rootId, string path, bool isDirectory)
    {
        await CloseDialogAsync();
        if (isDirectory) await GoAsync(Pane, PaneLocation.Folder(rootId, path));
        else await GoAsync(Pane, PaneLocation.Folder(rootId, EntryPath.Parent(path)), focusName: EntryPath.Name(path));
        FocusAfterRender("list");
    }
}
