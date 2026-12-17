using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Pages;

/// <summary>The search box, search runs, the command palette and Quick Open.</summary>
public partial class ExplorerPage
{
    private string searchText = "";
    private SearchScope? searchScopeOverride;
    private bool searchContent;
    private bool searchFocused;
    private bool searchPushed;
    private CancellationTokenSource? searchDelay;

    private SearchScope SearchScopeValue => searchScopeOverride ?? (Pane.Location.IsSearch ? Pane.Location.Scope : S.DefaultSearchScope);

    private static string ScopeLabel(SearchScope scope) => scope switch
    {
        SearchScope.CurrentFolder => "Filter folder",
        SearchScope.Subtree => "Subfolders",
        _ => "Everywhere",
    };

    private string SearchPlaceholder => searchContent
        ? "Search inside files… (ext:cs TODO)"
        : SearchScopeValue switch
        {
            SearchScope.CurrentFolder => "Filter this folder…",
            SearchScope.Subtree when Pane.Location.RootId.Length > 0 => $"Search in {CurrentFolderName}…",
            _ => "Search all locations…",
        };

    private string CurrentFolderName => Pane.Location.Path.Length > 0 ? EntryPath.Name(Pane.Location.Path) : RootName(Pane.Location.RootId);

    private async Task FocusSearchAsync(SearchScope? scope, bool content)
    {
        searchContent = content;
        if (scope is { } s) searchScopeOverride = s;
        if (content && SearchScopeValue == SearchScope.CurrentFolder) searchScopeOverride = SearchScope.Subtree;
        if (SearchScopeValue != SearchScope.AllLocations && Pane.Location.RootId.Length == 0) searchScopeOverride = SearchScope.AllLocations;
        if (SearchScopeValue == SearchScope.CurrentFolder) searchText = Pane.FilterText;
        var request = ++focusRequest;
        StateHasChanged();
        await Task.Yield();
        // Enter typed meanwhile may already have sent focus to the results; don't pull it back.
        if (request != focusRequest) return;
        await Interop.FocusElementAsync(searchInput, select: true);
    }

    private void OnSearchFocus()
    {
        searchFocused = true;
        searchPushed = false;
    }

    private void OnSearchBlur()
    {
        searchFocused = false;
    }

    private void OnSearchInput(ChangeEventArgs e)
    {
        searchText = e.Value?.ToString() ?? "";
        searchDelay?.Cancel();
        if (SearchScopeValue == SearchScope.CurrentFolder)
        {
            Pane.SetFilter(searchText, S.ShowHidden, S.FuzzyMatching);
            AfterCursorMove();
            return;
        }

        if (string.IsNullOrWhiteSpace(searchText)) return;
        var cts = searchDelay = new CancellationTokenSource();
        _ = InvokeAsync(async () =>
        {
            try
            {
                await Task.Delay(searchContent ? 650 : 300, cts.Token);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            await RunSearchFromBoxAsync();
        });
    }

    private async Task OnSearchKeyDownAsync(KeyboardEventArgs e)
    {
        switch (e.Key)
        {
            case "Enter":
                searchDelay?.Cancel();
                if (SearchScopeValue != SearchScope.CurrentFolder) await RunSearchFromBoxAsync();
                FocusAfterRender("list");
                break;
            case "Escape":
                searchDelay?.Cancel();
                if (searchText.Length > 0 && SearchScopeValue == SearchScope.CurrentFolder)
                {
                    searchText = "";
                    Pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
                }
                else if (searchText.Length > 0 && !Pane.Location.IsSearch)
                {
                    searchText = "";
                }
                else
                {
                    FocusAfterRender("list");
                }

                break;
            case "ArrowDown":
                FocusAfterRender("list");
                break;
        }
    }

    private void SetSearchScope(SearchScope scope)
    {
        searchScopeOverride = scope;
        if (scope == SearchScope.CurrentFolder) searchContent = false;
        if (scope != SearchScope.CurrentFolder && Pane.FilterText.Length > 0) Pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
    }

    private void ToggleContentSearch()
    {
        searchContent = !searchContent;
        if (searchContent && SearchScopeValue == SearchScope.CurrentFolder) searchScopeOverride = SearchScope.Subtree;
    }

    private async Task RunSearchFromBoxAsync()
    {
        var query = searchText.Trim();
        if (query.Length == 0) return;
        var basis = Pane.Location;
        var scope = SearchScopeValue;
        if (scope == SearchScope.CurrentFolder) return;
        if (basis.RootId.Length == 0) scope = SearchScope.AllLocations;
        var loc = PaneLocation.Search(query, scope, basis.RootId, basis.Path) with { Content = searchContent };
        if (loc == Pane.Location && Pane.Search is { IsRunning: true }) return;
        var kind = searchPushed && Pane.Location.IsSearch ? NavigationKind.Replace : NavigationKind.Push;
        searchPushed = true;
        History.RecordSearch(query, scope, searchContent);
        Pane.Search = null;
        Pane.Sort = new SortSpec(SortColumn.Relevance, false, false);
        await GoAsync(Pane, loc, kind);
    }

    /// <summary>Starts the search a search location describes and streams its results into the pane.</summary>
    private void AttachSearch(PaneState pane, PaneLocation loc)
    {
        FileSearchService.Cancel(pane.Search);
        if (loc.Query is null) return;
        var request = new SearchRequest
        {
            Query = loc.Query,
            Scope = loc.Scope,
            BaseRootId = loc.RootId,
            BasePath = loc.Path,
            Roots = Mounts.All,
            CurrentItems = loc.Scope == SearchScope.CurrentFolder ? Nav.Peek(loc.RootId, loc.Path)?.Entries : null,
            Exclusions = S.IndexExclusions,
            Fuzzy = S.FuzzyMatching,
            Concurrency = S.SearchConcurrency,
            BatchSize = S.IndexBatchSize,
            UseIndex = true,
            Content = loc.Content,
            ContentOptions = new ContentOptions
            {
                Regex = S.ContentRegex,
                MatchCase = S.ContentMatchCase,
                WholeWord = S.ContentWholeWord,
                MaxFileBytes = S.ContentSearchMaxFileKb * 1024L,
                MaxFiles = S.ContentSearchMaxFiles,
            },
        };
        var run = SearchService.Start(request);
        pane.Search = run;
        pane.Clear();
        run.Changed += () => OnSearchProgress(pane, run);
        _ = InvokeAsync(async () =>
        {
            try
            {
                await run.Completion;
            }
            catch (OperationCanceledException)
            {
            }

            OnSearchProgress(pane, run);
        });
    }

    private void OnSearchProgress(PaneState pane, SearchRun run)
    {
        if (pane.Search != run || disposed) return;
        pane.SetItems(run.Results, S.ShowHidden);
        if (pane.Sort.Column == SortColumn.Location) pane.Rebuild(S.ShowHidden, null, LocationText);
        if (pane == Pane) SchedulePreview();
        QueueRender();
    }

    private static string SearchStatusText(SearchRun run)
    {
        var count = run.Results.Count;
        var found = count == 1 ? "1 result" : $"{count:N0} results";
        var text = run.Status switch
        {
            SearchStatus.Running => $"Searching… {found} so far, {run.Scanned:N0} entries checked" + (run.Content ? $", {run.FilesRead:N0} files read" : ""),
            SearchStatus.Complete => $"{found} — search complete ({run.Scanned:N0} entries checked{(run.Content ? $", {run.FilesRead:N0} files read" : "")})",
            SearchStatus.Partial => $"{found} — partial results",
            SearchStatus.Cancelled => $"{found} — search cancelled; results are incomplete",
            _ => "Search failed",
        };
        if (run.LimitReached) text += $" (stopped at {run.ResultLimit:N0} results)";
        if (run.FinishedAt is { } end) text += $" · {Math.Max(0, end - run.StartedAt):N0} ms";
        return text;
    }

    // ---- command palette & Quick Open ---------------------------------------------------------

    private string? paletteMode;
    private string paletteInitial = "";

    private async Task OpenPaletteAsync(string mode, string initial = "")
    {
        if (quickLook) await CloseQuickLookAsync(restoreFocus: false);
        if (paletteMode is null) await Interop.SaveFocusAsync();
        // Re-opening in another mode replaces the palette.
        paletteMode = null;
        StateHasChanged();
        await Task.Yield();
        paletteMode = mode;
        paletteInitial = initial;
        StateHasChanged();
        if (mode == "files") _ = EnsureIndexesLoadedAsync();
    }

    /// <summary>Indexes are loaded from IndexedDB on first use; Quick Open refreshes once they arrive.</summary>
    private async Task EnsureIndexesLoadedAsync()
    {
        var loadedAny = false;
        foreach (var m in Mounts.All.Where(m => Index.HasIndex(m.Id) && Index.GetEntries(m.Id) is null).ToList())
        {
            loadedAny |= await Index.LoadAsync(m.Id) is not null;
        }

        if (loadedAny && paletteMode == "files")
        {
            QuickOpen.Reset();
            paletteRef?.Refresh();
        }
    }

    private async Task ClosePaletteAsync()
    {
        paletteMode = null;
        StateHasChanged();
        await Task.Yield();
        await Interop.RestoreFocusAsync();
    }

    private async Task ExecutePaletteItemAsync(PaletteItem item)
    {
        paletteMode = null;
        StateHasChanged();
        await Task.Yield();
        await Interop.RestoreFocusAsync();
        if (item.CommandId is { } id)
        {
            History.RecordCommand(id);
            await Commands.ExecuteAsync(id, CommandInvocation.Palette);
        }
        else if (item.Bookmark is { } b)
        {
            await OpenBookmarkAsync(b);
        }
        else if (item.Target is { } target)
        {
            await OpenRefAsync(target);
        }
        else if (item.Action is { } action)
        {
            await action();
        }

        StateHasChanged();
    }

    /// <summary>Opens a Quick Open result: folders navigate; files reveal in their folder and preview.</summary>
    private async Task OpenRefAsync(EntryRef target)
    {
        var mount = Mounts.Find(target.RootId);
        if (mount is null) return;
        if (!mount.IsAvailable && await Mounts.ReconnectAsync(mount.Id) != MountStatus.Connected)
        {
            Toast($"“{mount.DisplayName}” needs read permission (Reconnect).", warn: true);
            return;
        }

        if (target.IsDirectory)
        {
            await GoAsync(Pane, PaneLocation.Folder(target.RootId, target.Path));
        }
        else
        {
            await GoAsync(Pane, PaneLocation.Folder(target.RootId, EntryPath.Parent(target.Path)), focusName: EntryPath.Name(target.Path));
            if (Pane.Current?.Path == target.Path && !S.ShowPreview)
            {
                // Quick Look takes focus itself (arrows step through files, Esc returns to the list).
                await ShowQuickLookAsync();
                return;
            }
        }

        FocusAfterRender("list");
    }

    private IReadOnlyList<PaletteItem> PaletteProvider(string mode, string query) => mode switch
    {
        "commands" => CommandItems(query),
        "bookmarks" => BookmarkItems(query),
        _ => FileItems(query),
    };

    private IReadOnlyList<PaletteItem> CommandItems(string query)
    {
        var tokens = FuzzyMatcher.Tokenize(query);
        var items = new List<PaletteItem>();
        if (tokens.Length == 0)
        {
            var recent = Commands.All.Where(c => c.InPalette && History.CommandLastUsed(c.Id) > 0)
                .OrderByDescending(c => History.CommandLastUsed(c.Id)).Take(5).ToList();
            items.AddRange(recent.Select(c => CommandItem(c, "Recently used", null, 0)));
            foreach (var group in Commands.All.Where(c => c.InPalette && !recent.Contains(c)).GroupBy(c => c.Category))
            {
                items.AddRange(group.Select(c => CommandItem(c, group.Key, null, 0)));
            }

            return items;
        }

        foreach (var c in Commands.All.Where(c => c.InPalette))
        {
            var ranges = new List<MatchRange>();
            var score = FuzzyMatcher.ScoreAll(tokens, c.Title, c.Title.ToLowerInvariant(), true, ranges);
            if (score <= 0)
            {
                // Category and keywords also match, but rank lower and highlight nothing.
                var extra = c.Category + " " + c.Keywords + " " + c.Description;
                score = FuzzyMatcher.ScoreAll(tokens, extra, extra.ToLowerInvariant(), false) / 3;
                ranges.Clear();
            }

            if (score <= 0) continue;
            score += Math.Min(History.CommandUses(c.Id), 20) * 4;
            if (!c.Available) score -= 200;
            items.Add(CommandItem(c, "", ranges, score));
        }

        return items.OrderByDescending(i => i.Score).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase).Take(60).ToList();
    }

    private PaletteItem CommandItem(ExplorerCommand c, string group, IReadOnlyList<MatchRange>? ranges, int score) => new()
    {
        Title = c.Title,
        Detail = c.Description.Length > 0 ? c.Description : null,
        Meta = c.Category,
        Group = group,
        Icon = "command",
        Shortcut = ShortcutFor(c.Id),
        Ranges = ranges,
        Disabled = !c.Available,
        Score = score,
        CommandId = c.Id,
    };

    private IReadOnlyList<PaletteItem> BookmarkItems(string query) =>
        Bookmarks.Search(query).Select(b => new PaletteItem
        {
            Title = b.Name,
            Detail = b.Type == BookmarkType.Search ? $"Search: {b.Query}" : EntryPath.Display(RootName(b.RootId), b.Path),
            Meta = b.Category,
            Group = query.Length == 0 ? (b.Pinned ? "Pinned" : "Bookmarks") : "",
            Icon = b.Type == BookmarkType.Search ? "search" : b.Pinned ? "star" : "star-outline",
            IconClass = "sx-k-bookmark",
            Bookmark = b,
            Disabled = b.RootId.Length > 0 && Mounts.Find(b.RootId) is null,
        }).ToList();

    private IReadOnlyList<PaletteItem> FileItems(string query)
    {
        var extra = new List<QuickOpenCandidate>();
        foreach (var b in Bookmarks.All.Where(b => b.Type != BookmarkType.Search && Mounts.Find(b.RootId) is not null))
        {
            extra.Add(new QuickOpenCandidate(b.RootId, b.Path, b.Type == BookmarkType.Folder, QuickOpenSource.Bookmark, 120, DisplayName: b.Path.Length == 0 ? b.Name : null));
        }

        foreach (var r in History.RecentFiles.Take(50)) extra.Add(new QuickOpenCandidate(r.RootId, r.Path, false, QuickOpenSource.Recent, 60));
        foreach (var r in History.RecentFolders.Take(50)) extra.Add(new QuickOpenCandidate(r.RootId, r.Path, true, QuickOpenSource.Recent, 40));
        foreach (var r in History.FrequentFolders.Take(30)) extra.Add(new QuickOpenCandidate(r.RootId, r.Path, true, QuickOpenSource.Frequent, Math.Min(r.Count, 20) * 5));
        // Folders read this session cover locations without an index (and fresher state for indexed ones).
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var listings = Tab.Panes.Select(p => p.Listing).OfType<DirectoryListing>().Concat(Nav.Listings);
        foreach (var listing in listings)
        {
            if (!listing.Ok || !seen.Add(listing.RootId + "\0" + listing.Path)) continue;
            var visible = Tab.Panes.Any(p => p.Listing == listing);
            foreach (var e in listing.Entries) extra.Add(new QuickOpenCandidate(e.RootId, e.Path, e.IsDirectory, QuickOpenSource.Listing, visible ? 30 : 10, e.ModifiedMs));
        }

        foreach (var m in Mounts.All) extra.Add(new QuickOpenCandidate(m.Id, "", true, QuickOpenSource.Bookmark, 50, DisplayName: m.DisplayName));

        var roots = Mounts.All.Select(m => m.Id).ToList();
        var results = QuickOpen.Query(query, extra, 60, roots);
        return results.Select(r => new PaletteItem
        {
            Title = r.Path.Length == 0 ? RootName(r.RootId) : r.Name,
            Detail = r.Path.Length == 0 ? "Location" : EntryPath.Display(RootName(r.RootId), r.DirectoryPath),
            Meta = r.ModifiedMs is { } ms ? Format.Date(ms) : null,
            Group = query.Length == 0 ? r.Source switch
            {
                QuickOpenSource.Recent => "Recent",
                QuickOpenSource.Frequent => "Frequent",
                QuickOpenSource.Bookmark => "Bookmarks and locations",
                QuickOpenSource.Listing => "This folder",
                _ => "Files",
            } : "",
            Icon = r.Path.Length == 0 ? "drive" : r.IsDirectory ? "folder" : FileKinds.IconFor(r.Kind),
            IconClass = r.IsDirectory ? "sx-k-folder" : null,
            Ranges = r.NameRanges,
            Target = r.Ref,
            Score = r.Score,
        }).ToList();
    }

    /// <summary>States what Quick Open covered, so unindexed locations are never implied to be searched.</summary>
    private string? PaletteFooter(string mode, string query)
    {
        if (mode != "files") return null;
        var indexed = Mounts.All.Count(m => Index.HasIndex(m.Id));
        var total = Mounts.All.Count;
        if (total == 0) return "No locations yet — add a folder with " + ShortcutFor("location.add") + ".";
        var entries = Mounts.All.Sum(m => Index.GetEntries(m.Id)?.Count ?? 0);
        var text = indexed == 0
            ? "Matches recent items, bookmarks and folders opened this session only. Build a search index (Manage locations) to find any file by name."
            : $"Searching {entries:N0} indexed entries in {indexed} of {total} location{(total == 1 ? "" : "s")}, plus recent items and folders opened this session.";
        if (indexed > 0 && indexed < total) text += " Unindexed locations are not searched.";
        var stale = Mounts.All.Where(m => Index.Status(m.Id).State == IndexState.Stale).Select(m => m.DisplayName).ToList();
        if (stale.Count > 0) text += $" Index may be out of date: {string.Join(", ", stale)}.";
        return text;
    }
}
