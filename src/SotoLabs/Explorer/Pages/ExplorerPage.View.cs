using SotoLabs.Explorer.Components;
using SotoLabs.Explorer.Models;
using SotoLabs.Explorer.Services;

namespace SotoLabs.Explorer.Pages;

/// <summary>Small view helpers used by the markup.</summary>
public partial class ExplorerPage
{
    private CommandPalette? paletteRef;

    private static readonly (ViewMode Mode, string Icon, string Command)[] ViewButtons =
    [
        (ViewMode.Details, "details", "view.details"),
        (ViewMode.List, "list", "view.list"),
        (ViewMode.Grid, "grid", "view.grid"),
        (ViewMode.Columns, "columns", "view.columns"),
    ];

    private string PageTitleText => ready && !Pane.Location.IsEmpty ? $"{PaneTitle(Pane)} — File Explorer" : "File Explorer";

    private string AppStyle =>
        $"--sx-sidebar-w:{S.SidebarWidth}px;--sx-preview-w:{S.PreviewWidth}px;--sx-font-size:{S.FontSize}px;";

    private string Tip(string text, string commandId) => ShortcutFor(commandId) is { } keys ? $"{text} ({keys})" : text;

    private string TabTitle(ExplorerTab tab) => PaneTitle(tab.ActivePane);

    private string PaneTitle(PaneState pane)
    {
        var loc = pane.Location;
        if (loc.IsEmpty) return "Locations";
        if (loc.IsSearch) return loc.Title ?? $"“{loc.Query}”";
        return Format.Visible(loc.Path.Length == 0 ? RootName(loc.RootId) : EntryPath.Name(loc.Path));
    }

    private long RenderKeyFor(PaneState pane, bool active) =>
        ((long)pane.Version << 24) ^ ((long)settingsVersion << 4) ^ (active ? 1 : 0) ^ ((long)(pane.Location.GetHashCode() & 0xFFFF) << 8) ^ (S.ShowIcons ? 2 : 0);

    private string EmptyText(PaneState pane)
    {
        if (pane.Loading) return "Reading folder…";
        if (pane.Error is not null) return "";
        if (pane.FilterText.Length > 0) return "No items match the filter. Press Esc to clear it.";
        if (pane.Location.IsSearch)
        {
            return pane.Search?.IsRunning == true ? "Searching…" : "No results. Check the search syntax (Help → Search syntax) or widen the scope.";
        }

        if (pane.Location.IsEmpty) return "No locations. Add a folder to get started.";
        return pane.SourceCount > 0 ? "All items are hidden (names starting with a dot). Toggle hidden files to show them." : "This folder is empty.";
    }

    private void ClearFilter(PaneState pane)
    {
        pane.SetFilter("", S.ShowHidden, S.FuzzyMatching);
        if (pane == Pane) searchText = pane.Location.IsSearch ? pane.Location.Query ?? "" : "";
        revealCursor = true;
    }

    private async Task OnAddressNavigateAsync(AddressTarget? target)
    {
        if (target is null) await GoAsync(Pane, PaneLocation.None);
        else await GoFolderAsync(target.RootId, target.Path);
        FocusAfterRender("list");
    }

    private async Task DownloadOneAsync(FileEntry e)
    {
        if (e.IsDirectory) return;
        if (!await Fs.DownloadAsync(e.RootId, e.Path)) Toast($"Could not read “{e.Name}” to download it.", warn: true);
    }

    private string ItemsText()
    {
        var pane = Pane;
        if (pane.Location.IsEmpty) return Mounts.All.Count == 1 ? "1 location" : $"{Mounts.All.Count} locations";
        var shown = pane.View.Count;
        var text = pane.FilterText.Length > 0 ? $"{shown:N0} of {pane.SourceCount:N0} items" : (shown == 1 ? "1 item" : $"{shown:N0} items");
        var selected = pane.SelectedEntries.ToList();
        if (selected.Count > 1)
        {
            var bytes = selected.Where(e => !e.IsDirectory).Sum(e => e.Size ?? 0);
            text += $" · {selected.Count:N0} selected" + (bytes > 0 ? $" ({Format.Size(bytes)})" : "");
        }
        else if (pane.Current is { IsDirectory: false, Size: { } size } && !IsLocationEntry(pane.Current))
        {
            text += $" · {pane.Current.Name}: {Format.Size(size)}";
        }

        return text;
    }

    private IEnumerable<IndexProgress> RunningIndexes() =>
        Mounts.All.Select(m => Index.Progress(m.Id)).OfType<IndexProgress>().Where(p => p.Running);

    private IReadOnlyList<ProjectMarker> ProjectMarkers() =>
        Pane.Listing is { Ok: true } listing ? ProjectDetector.Detect(listing.Entries) : [];

    private static string Ago(long? ms) => ms is { } v ? Format.Ago(v, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) : "never";

    private static string IndexStatusText(IndexStatus status) => status.State switch
    {
        IndexState.NotIndexed => "Not indexed",
        IndexState.Building => status.Message ?? "Indexing…",
        IndexState.Failed => "Index failed: " + status.Message,
        _ => $"{status.Count:N0} entries · built {Ago(status.BuiltAt)}" + (status.Complete ? "" : " · incomplete")
             + (status.Errors > 0 ? $" · {status.Errors:N0} unreadable folders" : "")
             + (status.State == IndexState.Stale ? " · may be out of date" : ""),
    };

    private Task CopyPropertiesPathAsync() =>
        propertiesEntry is { } e ? CopyAsync([EntryPath.Display(RootName(e.RootId), e.Path)], "path") : Task.CompletedTask;
}
