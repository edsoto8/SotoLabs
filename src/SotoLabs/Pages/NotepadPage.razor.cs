using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;
using SotoLabs.Notepad.Components;
using SotoLabs.Notepad.Models;
using SotoLabs.Notepad.Services;

namespace SotoLabs.Pages;

/// <summary>
/// Notepad page: wires the UI components to the services and implements every command.
/// Text-processing rules live in the services (EncodingService, LineEndingService,
/// SearchService, DocumentService); browser specifics live in the JavaScript modules.
/// </summary>
public partial class NotepadPage
{
    private const int ZoomStep = 10;

    [Inject] private DocumentService Docs { get; set; } = default!;
    [Inject] private EditorInteropService Editor { get; set; } = default!;
    [Inject] private FileService Files { get; set; } = default!;
    [Inject] private SessionService Session { get; set; } = default!;
    [Inject] private SettingsService Settings { get; set; } = default!;
    [Inject] private EncodingService Encodings { get; set; } = default!;
    [Inject] private LineEndingService LineEndings { get; set; } = default!;
    [Inject] private SearchService Search { get; set; } = default!;
    [Inject] private EditorStatusStore Status { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "window")] public string? WindowKey { get; set; }
    [SupplyParameterFromQuery(Name = "transfer")] public string? Transfer { get; set; }

    private ElementReference appElement;
    private NotepadEditor? editor;
    private NotepadTabBar? tabBar;
    private NotepadMenuBar? menuBar;
    private FindReplacePanel? findPanel;
    private DotNetObjectReference<NotepadPage>? self;

    private EditorEnvironment env = new();
    private bool ready;
    private bool disposed;
    private bool storageFailed;
    // Depth of running commands; a counter so a nested command can't clear the guard of an outer one.
    private int busy;

    // Find / replace
    private bool findOpen;
    private bool replaceMode;
    private string findText = "";
    private string replaceText = "";
    private bool matchCase;
    private bool wrapAround = true;
    private string? findStatus;
    private CancellationTokenSource? incrementalSearch;

    // Popups and dialogs
    private MenuPopup? popup;
    private bool popupKeyboard;
    private DialogRequest? dialog;
    private SaveChangesRequest? saveChanges;
    private (int Current, int Total)? goToLine;
    private RenameRequest? rename;
    private bool settingsOpen;

    private readonly List<InfoMessage> infos = [];

    private bool RecoveryActive => Settings.Current.SessionRecovery && !storageFailed;

    private string ThemeAttribute => Settings.Current.Theme.ToString().ToLowerInvariant();

    private string WindowTitle
    {
        get
        {
            var doc = Docs.Active;
            return doc is null ? "Notepad" : $"{(doc.IsModified ? "*" : "")}{doc.DisplayName} - Notepad";
        }
    }

    private string LineEndingText
    {
        get
        {
            var doc = Docs.Active;
            if (doc is null) return "";
            return doc.HasMixedLineEndings ? $"Mixed ({doc.LineEnding.ShortName()})" : doc.LineEnding.DisplayName();
        }
    }

    private string EncodingText => Docs.Active?.Encoding.DisplayName() ?? "";

    // ---- Lifecycle ------------------------------------------------------------------------

    protected override void OnInitialized()
    {
        Docs.Changed += OnDocumentsChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;

        try
        {
            await InitializeAsync();
        }
        catch (JSException ex)
        {
            ShowInfo($"Notepad couldn't start correctly: {ex.Message}", InfoKind.Error);
        }

        ready = true;
        StateHasChanged();
    }

    private async Task InitializeAsync()
    {
        self = DotNetObjectReference.Create(this);
        await Settings.LoadAsync();

        var requested = SanitizeWindowKey(WindowKey) ?? "main";
        env = await Editor.InitAsync(editor!.Host, self, EditorOptions.From(Settings.Current, Settings.Current.SessionRecovery), requested);
        if (disposed) return;

        Session.SessionKey = env.Session;
        storageFailed = storageFailed || !env.StorageAvailable;
        await Files.InitAsync(appElement, self);
        await Editor.InitTabDragAsync(tabBar!.ListElement, self);
        await Session.LoadRecentAsync();

        if (Settings.Current.SessionRecovery && !storageFailed)
        {
            // A secondary window that is refreshed always restores its own tabs.
            if (Settings.Current.Startup == StartupBehavior.RestoreSession || env.IsSecondary)
            {
                await RestoreSessionAsync();
            }
        }
        else if (!storageFailed)
        {
            await Session.ClearCurrentAsync();
        }

        if (storageFailed && Settings.Current.SessionRecovery)
        {
            ShowInfo("Session recovery is unavailable because browser storage can't be used. Save your work to keep it.", InfoKind.Warning);
        }

        await Editor.ApplyOptionsAsync(EditorOptions.From(Settings.Current, RecoveryActive));

        if (Transfer == "1" && env.Session == requested)
        {
            var files = await Files.TakeTransferAsync(env.Session);
            await OpenPickedAsync(files, forceTabs: true);
        }

        if (Docs.Documents.Count == 0)
        {
            await NewTabAsync();
        }
        else if (Docs.ActiveId is not null)
        {
            await Editor.ActivateAsync(Docs.ActiveId, focus: true);
        }

        if (!env.IsSecondary && RecoveryActive) _ = Session.PruneStaleWindowsAsync();
        SaveSession();
    }

    private static string? SanitizeWindowKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 40) return null;
        return key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? key : null;
    }

    private async Task<bool> RestoreSessionAsync()
    {
        var session = await Session.LoadAsync();
        if (session is null || session.Documents.Count == 0) return false;

        var restored = new List<NotepadDocument>();
        var missing = 0;
        foreach (var snapshot in session.Documents)
        {
            var doc = NotepadDocument.FromSnapshot(snapshot);
            if (await Editor.RestoreDocumentAsync(doc.Id, doc.DisplayName, doc.TextModified) is not { } modified)
            {
                missing++;
                continue;
            }

            doc.TextModified = modified;

            if (snapshot.HasFileHandle)
            {
                doc.HasFileHandle = await Files.RestoreHandleAsync(env.Session, doc.Id);
                doc.HasSource = doc.HasFileHandle;
            }

            // The original text of a file with mixed line endings is not stored; saving will ask before converting.
            restored.Add(doc);
        }

        Docs.Load(restored, session.ActiveDocumentId, session.ClosedDocuments);
        await Editor.ReportFirstLinesAsync();
        if (missing > 0)
        {
            ShowInfo($"{missing} {(missing == 1 ? "tab" : "tabs")} from your last session couldn't be restored.", InfoKind.Warning);
        }

        return restored.Count > 0;
    }

    private void OnDocumentsChanged() => SaveSession();

    /// <summary>
    /// The editor reports modified-state changes once per frame; before deciding whether to prompt,
    /// ask for the current state so a keystroke made just before Close is never lost.
    /// </summary>
    private async Task SyncModifiedAsync()
    {
        var modified = (await Editor.GetModifiedDocumentsAsync()).ToHashSet();
        var changed = false;
        foreach (var doc in Docs.Documents)
        {
            var value = modified.Contains(doc.Id);
            if (doc.TextModified == value) continue;
            doc.TextModified = value;
            changed = true;
        }

        if (changed) Docs.NotifyChanged();
    }

    /// <summary>Leaving Notepad within the site: with session recovery off, unsaved text would be lost.</summary>
    private async Task OnBeforeInternalNavigationAsync(LocationChangingContext context)
    {
        if (disposed || !ready || RecoveryActive) return;
        try
        {
            await SyncModifiedAsync();
        }
        catch (JSException)
        {
        }

        var count = Docs.Documents.Count(d => d.IsModified);
        if (count == 0) return;
        if (AnyModalOpen)
        {
            context.PreventNavigation();
            return;
        }

        var answer = await AskAsync("Unsaved changes",
            $"{(count == 1 ? "1 tab has" : $"{count} tabs have")} unsaved changes, and session recovery is off. If you leave Notepad, the changes are lost.",
            new DialogButton("leave", "Leave without saving"), new DialogButton(DialogRequest.Cancel, "Stay", true));
        if (answer != "leave") context.PreventNavigation();
    }

    private void SaveSession()
    {
        if (RecoveryActive && !disposed) Session.ScheduleSave(Docs.ToSession);
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        // A debounced save that ran after the reset below would record an empty session and prune its texts.
        Session.CancelPendingSave();
        Docs.Changed -= OnDocumentsChanged;
        incrementalSearch?.Cancel();
        try
        {
            if (RecoveryActive && ready) await Session.SaveNowAsync(Docs.ToSession());
            await Editor.FlushAsync();
        }
        catch (JSDisconnectedException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        await Editor.DisposeAsync();
        await Files.DisposeAsync();
        self?.Dispose();

        // Scoped services outlive this page in WebAssembly; reset tab state for the next visit.
        Docs.Load([], null, []);
        Status.Reset();
    }

    // ---- Callbacks from JavaScript ---------------------------------------------------------

    [JSInvokable]
    public void OnEditorState(EditorState state)
    {
        if (state.DocumentId == Docs.ActiveId) Status.Update(state);
    }

    [JSInvokable]
    public void OnModifiedChanged(string id, bool modified)
    {
        var doc = Docs.Find(id);
        if (doc is null || doc.TextModified == modified) return;
        doc.TextModified = modified;
        Docs.NotifyChanged();
        StateHasChanged();
    }

    [JSInvokable]
    public Task OnCommand(string command) => RunCommandAsync(command);

    /// <summary>
    /// The first non-blank line of a document changed. Untitled tabs are named after it
    /// (e.g. "Shopping list") until they are saved or renamed.
    /// </summary>
    [JSInvokable]
    public async Task OnFirstLineChanged(string id, string line)
    {
        var doc = Docs.Find(id);
        if (doc is null || !doc.IsUntitled || disposed) return;
        var title = DocumentTitle.FromFirstLine(line);
        if (title == doc.ContentTitle) return;

        var before = doc.DisplayName;
        doc.ContentTitle = title;
        if (doc.DisplayName != before) await Editor.RenameDocumentAsync(doc.Id, doc.DisplayName);
        Docs.NotifyChanged();
        StateHasChanged();
    }

    [JSInvokable]
    public Task OnEditorContextMenu(double x, double y)
    {
        var state = Status.Current;
        var hasSelection = state.SelectedLength > 0;
        popupKeyboard = false;
        popup = new MenuPopup(
        [
            Item("Undo", NotepadCommands.Undo, state.CanUndo),
            Item("Redo", NotepadCommands.Redo, state.CanRedo),
            MenuEntry.Separator,
            Item("Cut", NotepadCommands.Cut, enabled: hasSelection),
            Item("Copy", NotepadCommands.Copy, enabled: hasSelection),
            Item("Paste", NotepadCommands.Paste),
            Item("Delete", NotepadCommands.Delete, enabled: hasSelection),
            MenuEntry.Separator,
            Item("Select all", NotepadCommands.SelectAll),
        ], x, y, Label: "Editor context menu");
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public async Task OnFilesDropped(PickedFile[] files)
    {
        if (!ready || disposed || AnyModalOpen || busy > 0)
        {
            // A prompt or file operation is in progress; opening now would interrupt it.
            foreach (var file in files) await Files.DiscardAsync(file.Token);
            if (!disposed && ready)
            {
                ShowInfo("Finish the current action, then drop the files again.", InfoKind.Info);
                StateHasChanged();
            }

            return;
        }

        busy++;
        try
        {
            await OpenPickedAsync(files, forceTabs: false);
        }
        finally
        {
            busy--;
        }

        StateHasChanged();
    }

    [JSInvokable]
    public Task OnTabDropped(string dragId, string targetId, bool after)
    {
        Docs.MoveRelative(dragId, targetId, after);
        StateHasChanged();
        return Task.CompletedTask;
    }

    [JSInvokable]
    public async Task OnWindowFocus()
    {
        if (Docs.Active is { } doc) await CheckExternalChangeAsync(doc);
    }

    [JSInvokable]
    public void OnStorageError(string message)
    {
        if (storageFailed) return;
        storageFailed = true;
        ShowInfo($"Session recovery stopped working ({message}). Unsaved changes may be lost if the page closes — save your work.", InfoKind.Warning);
        _ = Editor.ApplyOptionsAsync(EditorOptions.From(Settings.Current, false));
        StateHasChanged();
    }

    // ---- Commands --------------------------------------------------------------------------

    private bool AnyModalOpen => dialog is not null || saveChanges is not null || goToLine is not null || rename is not null || settingsOpen;

    private async Task RunCommandAsync(string command, string? argument = null)
    {
        if (!ready || AnyModalOpen || disposed) return;

        // Re-entrancy guard for file operations that show their own prompts.
        if (busy > 0 && command is NotepadCommands.Save or NotepadCommands.SaveAs or NotepadCommands.SaveAll or NotepadCommands.Open
                or NotepadCommands.CloseTab or NotepadCommands.CloseAllTabs or NotepadCommands.CloseOtherTabs)
        {
            return;
        }

        menuBar?.Close();
        popup = null;

        try
        {
            busy++;
            await ExecuteAsync(command, argument);
        }
        catch (JSException ex)
        {
            ShowInfo($"Something went wrong: {ex.Message}", InfoKind.Error);
        }
        catch (InvalidOperationException ex)
        {
            ShowInfo($"Something went wrong: {ex.Message}", InfoKind.Error);
        }
        finally
        {
            busy--;
        }

        StateHasChanged();
    }

    private async Task ExecuteAsync(string command, string? argument)
    {
        var doc = Docs.Active;
        switch (command)
        {
            case NotepadCommands.NewTab:
                await NewTabAsync();
                break;
            case NotepadCommands.NewWindow:
                if (!await Files.OpenWindowAsync(Navigation.ToAbsoluteUri("notepad").ToString()))
                {
                    ShowInfo("Your browser blocked the new window. Allow pop-ups for this site and try again.", InfoKind.Warning);
                }

                break;
            case NotepadCommands.Open:
                await OpenPickedAsync(await Files.PickFilesAsync(), forceTabs: false);
                break;
            case NotepadCommands.Save when doc is not null:
                await SaveAsync(doc);
                break;
            case NotepadCommands.SaveAs when doc is not null:
                await SaveAsAsync(doc);
                break;
            case NotepadCommands.SaveAll:
                await SaveAllAsync();
                break;
            case NotepadCommands.DownloadCopy when doc is not null:
                await DownloadAsync(doc, markSaved: false, askName: false);
                break;
            case NotepadCommands.Print when doc is not null:
                await Editor.PrintAsync(doc.DisplayName);
                break;
            case NotepadCommands.CloseTab when doc is not null:
                await CloseTabAsync(argument is null ? doc : Docs.Find(argument) ?? doc);
                break;
            case NotepadCommands.CloseAllTabs:
                await CloseTabsAsync(Docs.Documents.ToList());
                break;
            case NotepadCommands.CloseOtherTabs:
                var keep = argument ?? Docs.ActiveId;
                await CloseTabsAsync(Docs.Documents.Where(d => d.Id != keep).ToList());
                break;
            case NotepadCommands.ReopenClosedTab:
                await ReopenClosedTabAsync();
                break;
            case "openRecent" when argument is not null:
                await OpenRecentAsync(argument);
                break;
            case "clearRecent":
                await ClearRecentAsync();
                break;
            case "renameTab" when argument is not null:
                await RenameTabAsync(argument);
                break;
            case "saveTab" when argument is not null && Docs.Find(argument) is { } target:
                await SaveAsync(target);
                break;
            case "moveTabLeft" when argument is not null:
                Docs.Move(argument, Docs.IndexOf(argument) - 1);
                break;
            case "moveTabRight" when argument is not null:
                Docs.Move(argument, Docs.IndexOf(argument) + 1);
                break;

            case NotepadCommands.Undo:
            case NotepadCommands.Redo:
            case NotepadCommands.Cut:
            case NotepadCommands.Copy:
            case NotepadCommands.Paste:
            case NotepadCommands.Delete:
            case NotepadCommands.SelectAll:
                var result = await Editor.CommandAsync(command);
                if (!result.Ok && result.Message is not null) ShowInfo(result.Message, InfoKind.Warning);
                break;

            case NotepadCommands.Find:
                await OpenFindAsync(replace: false);
                break;
            case NotepadCommands.Replace:
                await OpenFindAsync(replace: true);
                break;
            case NotepadCommands.FindNext:
                await FindAsync(forward: true, fromPanel: false);
                break;
            case NotepadCommands.FindPrevious:
                await FindAsync(forward: false, fromPanel: false);
                break;
            case NotepadCommands.GoToLine when doc is not null:
                await OpenGoToLineAsync(doc);
                break;
            case NotepadCommands.TimeDate when doc is not null:
                var now = DateTime.Now;
                await Editor.InsertAsync(doc.Id, $"{now.ToString("t", CultureInfo.CurrentCulture)} {now.ToString("d", CultureInfo.CurrentCulture)}");
                break;

            case NotepadCommands.ZoomIn:
                await UpdateSettingsAsync(s => s.ZoomPercent = Math.Min(NotepadSettings.MaxZoom, s.ZoomPercent + ZoomStep));
                break;
            case NotepadCommands.ZoomOut:
                await UpdateSettingsAsync(s => s.ZoomPercent = Math.Max(NotepadSettings.MinZoom, s.ZoomPercent - ZoomStep));
                break;
            case NotepadCommands.ZoomReset:
                await UpdateSettingsAsync(s => s.ZoomPercent = 100);
                break;
            case NotepadCommands.WordWrap:
                await UpdateSettingsAsync(s => s.WordWrap = !s.WordWrap);
                break;
            case NotepadCommands.StatusBar:
                await UpdateSettingsAsync(s => s.ShowStatusBar = !s.ShowStatusBar);
                break;
            case NotepadCommands.NextTab:
                if (Docs.Neighbor(1) is { } next) await SwitchToAsync(next);
                break;
            case NotepadCommands.PreviousTab:
                if (Docs.Neighbor(-1) is { } previous) await SwitchToAsync(previous);
                break;
            case NotepadCommands.Settings:
                settingsOpen = true;
                break;
            case NotepadCommands.FocusMenu:
                if (menuBar is not null) await menuBar.OpenAsync("File");
                break;

            case "setEncoding" when doc is not null && Enum.TryParse<TextEncoding>(argument, out var encoding):
                SetEncoding(doc, encoding);
                break;
            case "reopenEncoding" when doc is not null && Enum.TryParse<TextEncoding>(argument, out var reopenEncoding):
                await ReopenWithEncodingAsync(doc, reopenEncoding);
                break;
            case "setLineEnding" when doc is not null && Enum.TryParse<LineEnding>(argument, out var ending):
                SetLineEnding(doc, ending);
                break;
        }
    }

    private Task OnMenuSelectAsync(MenuEntry entry) =>
        entry.Command is null ? Task.CompletedTask : RunCommandAsync(entry.Command, entry.Argument);

    private async Task FocusEditorAsync()
    {
        if (!AnyModalOpen) await Editor.FocusAsync();
    }

    private async Task ClosePopupAsync()
    {
        popup = null;
        await FocusEditorAsync();
    }

    // ---- Menus -----------------------------------------------------------------------------

    private string? Keys(string command) => KeyboardShortcuts.DisplayFor(command, env.IsMac);

    private MenuEntry Item(string label, string command, bool enabled = true, string? argument = null, bool? isChecked = null,
        string? hint = null, bool shortcut = true) => new()
        {
            Label = label,
            Command = command,
            Argument = argument,
            Enabled = enabled,
            Checked = isChecked,
            Hint = hint,
            Shortcut = shortcut ? Keys(command) : null,
        };

    private IReadOnlyList<MenuEntry> BuildMenu(string name)
    {
        var doc = Docs.Active;
        var direct = Files.Capabilities.DirectSave;
        var state = Status.Current;
        var hasSelection = state.SelectedLength > 0;
        var canFindAgain = !string.IsNullOrEmpty(findText);

        return name switch
        {
            "File" =>
            [
                Item("New tab", NotepadCommands.NewTab),
                Item("New window", NotepadCommands.NewWindow),
                Item("Open…", NotepadCommands.Open),
                new MenuEntry { Label = "Recent files", Children = BuildRecentMenu() },
                MenuEntry.Separator,
                Item(direct ? "Save" : "Save (download)", NotepadCommands.Save, doc is not null,
                    hint: direct ? null : "This browser can't write to files directly, so saving downloads a copy."),
                Item(direct ? "Save as…" : "Save as (download)…", NotepadCommands.SaveAs, doc is not null),
                Item("Save all", NotepadCommands.SaveAll, Docs.ModifiedDocuments.Any()),
                Item("Download a copy", NotepadCommands.DownloadCopy, doc is not null, shortcut: false,
                    hint: "Downloads the document without changing where it is saved."),
                MenuEntry.Separator,
                Item("Print…", NotepadCommands.Print, doc is not null),
                MenuEntry.Separator,
                Item("Close tab", NotepadCommands.CloseTab, doc is not null),
                Item("Close all tabs", NotepadCommands.CloseAllTabs),
                Item("Reopen closed tab", NotepadCommands.ReopenClosedTab, Docs.ClosedDocuments.Count > 0),
            ],
            "Edit" =>
            [
                Item("Undo", NotepadCommands.Undo, Status.Current.CanUndo),
                Item("Redo", NotepadCommands.Redo, Status.Current.CanRedo),
                MenuEntry.Separator,
                Item("Cut", NotepadCommands.Cut, hasSelection),
                Item("Copy", NotepadCommands.Copy, hasSelection),
                Item("Paste", NotepadCommands.Paste),
                Item("Delete", NotepadCommands.Delete),
                MenuEntry.Separator,
                Item("Find", NotepadCommands.Find),
                Item("Find next", NotepadCommands.FindNext, canFindAgain),
                Item("Find previous", NotepadCommands.FindPrevious, canFindAgain),
                Item("Replace", NotepadCommands.Replace),
                Item("Go to line", NotepadCommands.GoToLine),
                MenuEntry.Separator,
                Item("Select all", NotepadCommands.SelectAll),
                Item("Time/Date", NotepadCommands.TimeDate),
            ],
            "View" =>
            [
                new MenuEntry
                {
                    Label = "Zoom",
                    Children =
                    [
                        Item("Zoom in", NotepadCommands.ZoomIn, Settings.Current.ZoomPercent < NotepadSettings.MaxZoom),
                        Item("Zoom out", NotepadCommands.ZoomOut, Settings.Current.ZoomPercent > NotepadSettings.MinZoom),
                        Item("Restore default zoom", NotepadCommands.ZoomReset),
                    ],
                },
                Item("Status bar", NotepadCommands.StatusBar, isChecked: Settings.Current.ShowStatusBar),
                Item("Word wrap", NotepadCommands.WordWrap, isChecked: Settings.Current.WordWrap),
                MenuEntry.Separator,
                Item("Next tab", NotepadCommands.NextTab, Docs.Documents.Count > 1),
                Item("Previous tab", NotepadCommands.PreviousTab, Docs.Documents.Count > 1),
            ],
            _ => [],
        };
    }

    private IReadOnlyList<MenuEntry> BuildRecentMenu()
    {
        var entries = Session.Recent.Entries
            .Select(r => new MenuEntry { Label = r.Name, Command = "openRecent", Argument = r.Id, Hint = r.HasHandle ? null : "Choose this file again in the Open dialog." })
            .ToList();
        if (entries.Count == 0) entries.Add(new MenuEntry { Label = "No recent files", Enabled = false });
        entries.Add(MenuEntry.Separator);
        entries.Add(new MenuEntry { Label = "Clear recent files", Command = "clearRecent", Enabled = Session.Recent.Entries.Count > 0 });
        return entries;
    }

    private async Task ShowTabContextMenuAsync((string Id, double X, double Y) args)
    {
        var doc = Docs.Find(args.Id);
        if (doc is null) return;
        var (x, y) = (args.X, args.Y);
        popupKeyboard = x == 0 && y == 0;
        if (popupKeyboard && tabBar is not null)
        {
            var rect = await Editor.GetRectAsync(tabBar.ListElement);
            x = rect?.Left ?? 0;
            y = rect?.Bottom ?? 0;
        }

        var index = Docs.IndexOf(doc.Id);
        popup = new MenuPopup(
        [
            Item("Close tab", NotepadCommands.CloseTab, argument: doc.Id),
            Item("Close other tabs", NotepadCommands.CloseOtherTabs, Docs.Documents.Count > 1, doc.Id, shortcut: false),
            Item("Close all tabs", NotepadCommands.CloseAllTabs, shortcut: false),
            MenuEntry.Separator,
            Item("Rename…", "renameTab", !doc.HasFileHandle, doc.Id, hint: doc.HasFileHandle ? "Files saved on this device keep their file name." : null),
            Item("Save", "saveTab", argument: doc.Id),
            MenuEntry.Separator,
            Item("Move left", "moveTabLeft", index > 0, doc.Id),
            Item("Move right", "moveTabRight", index < Docs.Documents.Count - 1, doc.Id),
            MenuEntry.Separator,
            Item("Reopen closed tab", NotepadCommands.ReopenClosedTab, Docs.ClosedDocuments.Count > 0),
        ], x, y, Label: "Tab menu");
    }

    private async Task ShowEncodingMenuAsync(MouseEventArgs e)
    {
        var doc = Docs.Active;
        if (doc is null) return;
        popupKeyboard = e.Detail == 0;
        var reopen = TextEncodingExtensions.All
            .Select(enc => Item(enc.Description(), "reopenEncoding", doc.HasSource, enc.ToString(), shortcut: false))
            .ToList();
        var entries = new List<MenuEntry> { new() { Label = "Save with encoding", Enabled = false } };
        entries.AddRange(TextEncodingExtensions.All.Select(enc =>
            Item(enc.Description(), "setEncoding", argument: enc.ToString(), isChecked: doc.Encoding == enc, shortcut: false) with { IsRadio = true }));
        entries.Add(MenuEntry.Separator);
        entries.Add(new MenuEntry
        {
            Label = "Reopen with encoding",
            Enabled = doc.HasSource,
            Hint = doc.HasSource ? null : "Only files opened in this session (or saved with direct file access) can be reopened.",
            Children = reopen,
        });
        popup = new MenuPopup(entries, e.ClientX - 120, e.ClientY - 8, OpenUpward: true, Label: "Encoding");
        await Task.CompletedTask;
    }

    private Task ShowLineEndingMenuAsync(MouseEventArgs e)
    {
        var doc = Docs.Active;
        if (doc is null) return Task.CompletedTask;
        popupKeyboard = e.Detail == 0;
        var entries = Enum.GetValues<LineEnding>()
            .Select(le => Item(le.DisplayName(), "setLineEnding", argument: le.ToString(),
                isChecked: doc.LineEnding == le && !doc.HasMixedLineEndings, shortcut: false) with { IsRadio = true })
            .ToList();
        popup = new MenuPopup(entries, e.ClientX - 80, e.ClientY - 8, OpenUpward: true, Label: "Line endings");
        return Task.CompletedTask;
    }

    // ---- Tabs ------------------------------------------------------------------------------

    private async Task NewTabAsync()
    {
        var doc = Docs.CreateUntitled(Settings.Current.DefaultEncoding, Settings.Current.DefaultLineEnding);
        await Editor.CreateDocumentAsync(doc.Id, doc.Name, "", modified: false);
        Docs.Add(doc);
        await SwitchToAsync(doc.Id);
    }

    private async Task SwitchToAsync(string id, bool focus = true)
    {
        Docs.Activate(id);
        findStatus = null;
        await Editor.ActivateAsync(id, focus);
        if (tabBar is not null) await Editor.ScrollTabIntoViewAsync(tabBar.ListElement, id);
        if (Docs.Find(id) is { } doc) await CheckExternalChangeAsync(doc);
        StateHasChanged();
    }

    private async Task FocusTabAsync(string id)
    {
        await SwitchToAsync(id, focus: false);
        await Editor.FocusTabAsync(id);
    }

    private Task MoveTabAsync((string Id, int Index) move)
    {
        Docs.Move(move.Id, move.Index);
        return Editor.FocusTabAsync(move.Id).AsTask();
    }

    private Task CloseTabByIdAsync(string id) => RunCommandAsync(NotepadCommands.CloseTab, id);

    private async Task RenameTabAsync(string id)
    {
        var doc = Docs.Find(id);
        if (doc is null) return;
        if (doc.HasFileHandle)
        {
            ShowInfo("This tab is linked to a file on your device; use Save as to save it under another name.", InfoKind.Info);
            return;
        }

        var name = await AskNameAsync(new RenameRequest("Rename", "Name", "Rename", doc.DisplayName,
            "Used as the file name when you save or download this document."));
        if (name is null) return;
        doc.Name = name;
        // A chosen name stays: the tab no longer follows the first line of the text.
        doc.HasCustomName = true;
        await Editor.RenameDocumentAsync(doc.Id, name);
        Docs.NotifyChanged();
        await FocusEditorAsync();
    }

    /// <summary>Closes one tab, asking to save unsaved changes. Returns false if the user cancelled.</summary>
    private async Task<bool> CloseTabAsync(NotepadDocument doc)
    {
        await SyncModifiedAsync();
        if (doc.IsModified)
        {
            if (Docs.ActiveId != doc.Id) await SwitchToAsync(doc.Id);
            var choice = await AskSaveChangesAsync(doc);
            if (choice == SaveChangesDialog.SaveChoice.Cancel) return false;
            if (choice == SaveChangesDialog.SaveChoice.Save && !await SaveAsync(doc)) return false;
        }

        await CloseDocumentCoreAsync(doc);
        if (Docs.Documents.Count == 0) await NewTabAsync();
        else if (Docs.ActiveId is not null) await SwitchToAsync(Docs.ActiveId);
        return true;
    }

    private async Task CloseTabsAsync(List<NotepadDocument> targets)
    {
        await SyncModifiedAsync();
        foreach (var doc in targets)
        {
            if (Docs.Find(doc.Id) is null) continue;
            if (doc.IsModified)
            {
                await SwitchToAsync(doc.Id);
                var choice = await AskSaveChangesAsync(doc);
                if (choice == SaveChangesDialog.SaveChoice.Cancel) break;
                if (choice == SaveChangesDialog.SaveChoice.Save && !await SaveAsync(doc)) break;
            }

            await CloseDocumentCoreAsync(doc);
        }

        if (Docs.Documents.Count == 0) await NewTabAsync();
        else if (Docs.ActiveId is not null) await SwitchToAsync(Docs.ActiveId);
    }

    /// <summary>Removes a tab without prompting. Non-empty tabs can be reopened later.</summary>
    private async Task CloseDocumentCoreAsync(NotepadDocument doc)
    {
        var state = await Editor.GetStateAsync(doc.Id);
        var keep = !(doc.IsUntitled && (state?.Length ?? 0) == 0);
        if (keep)
        {
            var snapshot = doc.ToSnapshot();
            snapshot.ClosedAt = DateTimeOffset.UtcNow;
            foreach (var evicted in Docs.PushClosed(snapshot))
            {
                await Files.DetachAsync(evicted);
                await Editor.ForgetClosedAsync(evicted);
            }
        }

        if (findOpen) await Editor.ClearHighlightAsync();
        await Editor.CloseDocumentAsync(doc.Id, keep);
        if (!keep) await Files.DetachAsync(doc.Id);
        Docs.Remove(doc.Id);
    }

    private async Task ReopenClosedTabAsync()
    {
        var snapshot = Docs.PopClosed();
        if (snapshot is null)
        {
            ShowInfo("There are no recently closed tabs.", InfoKind.Info);
            return;
        }

        var doc = NotepadDocument.FromSnapshot(snapshot);
        if (await Editor.RestoreDocumentAsync(doc.Id, doc.DisplayName, doc.TextModified) is not { } modified)
        {
            ShowInfo($"“{doc.DisplayName}” can't be reopened because its text is no longer stored.", InfoKind.Warning);
            return;
        }

        doc.TextModified = modified;

        doc.HasSource = await Files.HasSourceAsync(doc.Id);
        if (snapshot.HasFileHandle && !doc.HasSource)
        {
            doc.HasSource = await Files.RestoreHandleAsync(env.Session, doc.Id);
        }

        doc.HasFileHandle = snapshot.HasFileHandle && doc.HasSource;
        Docs.Add(doc);
        await Editor.ReportFirstLinesAsync();
        await SwitchToAsync(doc.Id);
    }

    // ---- Opening files ---------------------------------------------------------------------

    private async Task OpenPickedAsync(IReadOnlyList<PickedFile> files, bool forceTabs)
    {
        if (files.Count == 0) return;

        if (!forceTabs && Settings.Current.OpenFilesIn == OpenFilesIn.NewWindow)
        {
            var url = Navigation.ToAbsoluteUri("notepad").ToString();
            if (await Files.OpenWindowAsync(url, files.Select(f => f.Token))) return;
            ShowInfo("Your browser blocked the new window, so the files opened in tabs instead. Allow pop-ups to open files in new windows.", InfoKind.Warning);
        }

        foreach (var file in files) await OpenFileAsync(file);
    }

    private async Task OpenFileAsync(PickedFile file)
    {
        var existing = await Files.FindOpenDocumentAsync(file.Token);
        if (existing is not null && Docs.Find(existing) is not null)
        {
            await Files.DiscardAsync(file.Token);
            await SwitchToAsync(existing);
            ShowInfo($"“{file.Name}” is already open.", InfoKind.Info);
            return;
        }

        if (file.Size > FileService.MaxFileBytes)
        {
            await Files.DiscardAsync(file.Token);
            ShowInfo($"“{file.Name}” is {FormatSize(file.Size)}. Notepad can open files up to {FormatSize(FileService.MaxFileBytes)}.", InfoKind.Error);
            return;
        }

        if (file.Size > FileService.LargeFileBytes)
        {
            var answer = await AskAsync("Large file", $"“{file.Name}” is {FormatSize(file.Size)}. Large files can make typing, searching and saving slower. Open it anyway?",
                new DialogButton("open", "Open", true), new DialogButton(DialogRequest.Cancel, "Cancel"));
            if (answer != "open")
            {
                await Files.DiscardAsync(file.Token);
                return;
            }
        }

        byte[] bytes;
        try
        {
            bytes = await Files.ReadBytesAsync(file.Token);
        }
        catch (JSException ex)
        {
            await Files.DiscardAsync(file.Token);
            ShowInfo($"“{file.Name}” couldn't be read: {ex.Message}", InfoKind.Error);
            return;
        }

        var decoded = Encodings.DecodeAuto(bytes, Settings.Current.DefaultEncoding);
        if (decoded.LooksBinary)
        {
            var answer = await AskAsync("Open file", $"“{file.Name}” doesn't look like a text file. Editing and saving it could damage it. Open it anyway?",
                new DialogButton("open", "Open"), new DialogButton(DialogRequest.Cancel, "Cancel", true));
            if (answer != "open")
            {
                await Files.DiscardAsync(file.Token);
                return;
            }
        }

        var eol = LineEndings.Detect(decoded.Text);
        var doc = new NotepadDocument
        {
            Name = file.Name,
            IsUntitled = false,
            HasFileHandle = file.HasHandle,
            HasSource = true,
            Encoding = decoded.Encoding,
            OmitBom = decoded.OmitBom,
            LineEnding = eol.Dominant ?? Settings.Current.DefaultLineEnding,
            HasMixedLineEndings = eol.IsMixed,
            OriginalMixedText = eol.IsMixed ? decoded.Text : null,
            HasDecodingErrors = decoded.HasDecodingErrors,
            FileLastModified = file.LastModified,
        };

        // Like Notepad, an untouched empty tab is replaced by the opened file.
        var replace = Docs.Active is { IsUntitled: true, IsModified: false } current &&
                      (await Editor.GetStateAsync(current.Id))?.Length == 0
            ? Docs.Active
            : null;

        await Editor.CreateDocumentAsync(doc.Id, doc.Name, LineEndings.Normalize(decoded.Text), modified: false);
        await Files.AttachAsync(file.Token, doc.Id, env.Session, RecoveryActive);
        Docs.Add(doc);
        if (replace is not null) await CloseDocumentCoreAsync(replace);
        await SwitchToAsync(doc.Id);
        await AddRecentAsync(doc);

        if (decoded.HasDecodingErrors)
        {
            ShowInfo($"Some bytes in “{doc.DisplayName}” aren't valid {doc.Encoding.DisplayName()} and are shown as �. Try Reopen with encoding from the status bar.", InfoKind.Warning);
        }
        else if (eol.IsMixed)
        {
            ShowInfo($"“{doc.DisplayName}” mixes different line endings. They're kept unless you edit and save, in which case Notepad will ask before converting them.", InfoKind.Info);
        }
    }

    private async Task AddRecentAsync(NotepadDocument doc)
    {
        var remembered = await Files.RememberRecentAsync(doc.Id, doc.Name);
        var evicted = await Session.TouchRecentAsync(new RecentFile
        {
            Id = remembered.Id,
            Name = doc.Name,
            OpenedAt = DateTimeOffset.UtcNow,
            HasHandle = remembered.HasHandle,
        });
        foreach (var id in evicted) await Files.ForgetRecentAsync(id);
    }

    private async Task OpenRecentAsync(string id)
    {
        var entry = Session.Recent.Entries.FirstOrDefault(r => r.Id == id);
        if (entry is null) return;

        if (entry.HasHandle && Files.Capabilities.OpenPicker)
        {
            var result = await Files.OpenRecentAsync(id);
            if (result is { Ok: true, File: not null })
            {
                await OpenPickedAsync([result.File], forceTabs: false);
                return;
            }

            if (result.Error == "NotFoundError")
            {
                await Session.RemoveRecentAsync(id);
                await Files.ForgetRecentAsync(id);
                ShowInfo($"“{entry.Name}” can't be found. It may have been moved or deleted.", InfoKind.Warning);
            }
            else
            {
                ShowInfo($"“{entry.Name}” couldn't be opened: {result.Message}", InfoKind.Warning);
            }

            return;
        }

        ShowInfo($"Your browser can't reopen files automatically. Choose “{entry.Name}” in the Open dialog.", InfoKind.Info);
        await OpenPickedAsync(await Files.PickFilesAsync(), forceTabs: false);
    }

    private async Task ClearRecentAsync()
    {
        await Session.ClearRecentAsync();
        await Files.ClearRecentAsync();
    }

    // ---- Saving ----------------------------------------------------------------------------

    private sealed record PreparedSave(byte[] Bytes, int Version, TextEncoding Encoding, bool ConvertedMixed);

    /// <summary>Save: writes to the original file when possible, otherwise Save As (or a download).</summary>
    private async Task<bool> SaveAsync(NotepadDocument doc)
    {
        if (!doc.HasFileHandle)
        {
            // Without direct file access, a document that already has a name is downloaded again.
            if (!Files.Capabilities.SavePicker && !doc.IsUntitled) return await DownloadAsync(doc, markSaved: true, askName: false);
            return await SaveAsAsync(doc);
        }

        var info = await Files.GetFileInfoAsync(doc.Id);
        if (info is { LastModified: > 0 } && doc.FileLastModified is { } known && info.LastModified > known)
        {
            var answer = await AskAsync("File changed on disk",
                $"“{doc.DisplayName}” was changed by another program after you opened it. Saving will overwrite those changes.",
                new DialogButton("overwrite", "Overwrite"), new DialogButton("saveas", "Save as…"),
                new DialogButton(DialogRequest.Cancel, "Cancel", true));
            if (answer == "saveas") return await SaveAsAsync(doc);
            if (answer != "overwrite") return false;
        }

        var prepared = await PrepareBytesAsync(doc);
        if (prepared is null) return false;

        var result = await Files.WriteSourceAsync(doc.Id, prepared.Bytes);
        if (!result.Ok)
        {
            await Editor.ReleaseExtractAsync(doc.Id);
            var reason = (result.PermissionDenied ? "permission to write the file was denied" : result.Message ?? result.Error ?? "unknown error").TrimEnd('.');
            var answer = await AskAsync("Couldn't save", $"“{doc.DisplayName}” couldn't be saved: {reason}. Do you want to save it as a different file?",
                new DialogButton("saveas", "Save as…", true), new DialogButton(DialogRequest.Cancel, "Cancel"));
            return answer == "saveas" && await SaveAsAsync(doc);
        }

        await CompleteSaveAsync(doc, prepared, result.LastModified, null);
        return true;
    }

    private async Task<bool> SaveAsAsync(NotepadDocument doc)
    {
        if (!Files.Capabilities.SavePicker) return await DownloadAsync(doc, markSaved: true, askName: true);

        // Show the picker first, while the click still counts as a user gesture.
        var target = await Files.PickSaveTargetAsync(doc.SuggestedFileName);
        if (target is null) return false;
        if (!target.Ok || string.IsNullOrEmpty(target.Token))
        {
            ShowInfo($"The save dialog couldn't be opened: {target.Message}", InfoKind.Error);
            return false;
        }

        var prepared = await PrepareBytesAsync(doc);
        if (prepared is null)
        {
            await Files.DiscardAsync(target.Token);
            return false;
        }

        var result = await Files.WriteTokenAsync(target.Token, prepared.Bytes);
        if (!result.Ok)
        {
            await Files.DiscardAsync(target.Token);
            await Editor.ReleaseExtractAsync(doc.Id);
            ShowInfo($"“{target.Name}” couldn't be saved: {result.Message}", InfoKind.Error);
            return false;
        }

        await Files.DetachAsync(doc.Id);
        await Files.AttachAsync(target.Token, doc.Id, env.Session, RecoveryActive);
        doc.HasFileHandle = true;
        doc.HasSource = true;
        await CompleteSaveAsync(doc, prepared, result.LastModified, result.Name ?? target.Name);
        await AddRecentAsync(doc);
        return true;
    }

    /// <summary>Downloads the document. With <paramref name="markSaved"/> it counts as saving (browsers without file access).</summary>
    private async Task<bool> DownloadAsync(NotepadDocument doc, bool markSaved, bool askName)
    {
        var name = doc.SuggestedFileName;
        if (askName)
        {
            var chosen = await AskNameAsync(new RenameRequest("Save as", "File name", "Download", name,
                "Your browser can't save directly to files, so Notepad downloads the document to your Downloads folder."));
            if (chosen is null) return false;
            name = chosen;
        }

        var prepared = await PrepareBytesAsync(doc);
        if (prepared is null) return false;
        await Files.DownloadAsync(name, prepared.Bytes);

        if (markSaved)
        {
            await CompleteSaveAsync(doc, prepared, null, name);
            ShowInfo($"Downloaded “{name}”. This browser can't overwrite files, so the copy is in your Downloads folder.", InfoKind.Info, autoDismiss: true);
        }
        else
        {
            await Editor.ReleaseExtractAsync(doc.Id);
            ShowInfo($"Downloaded a copy of “{doc.DisplayName}” as “{name}”. The document itself was not saved.", InfoKind.Info, autoDismiss: true);
        }

        return true;
    }

    /// <summary>
    /// Produces the bytes to write: applies line endings and encoding, and asks before anything
    /// would be changed silently (mixed line endings, undecodable bytes, unrepresentable characters).
    /// </summary>
    private async Task<PreparedSave?> PrepareBytesAsync(NotepadDocument doc)
    {
        var (text, version) = await Editor.GetTextAsync(doc.Id, forSave: true);
        string output;
        var convertedMixed = false;

        if (doc.HasMixedLineEndings)
        {
            if (doc.OriginalMixedText is { } original && LineEndings.Normalize(original) == text)
            {
                output = original;
            }
            else
            {
                var answer = await AskAsync("Mixed line endings",
                    $"“{doc.DisplayName}” uses a mix of line endings. Saving will convert all of them to {doc.LineEnding.DisplayName()}.",
                    new DialogButton("convert", "Convert and save", true), new DialogButton(DialogRequest.Cancel, "Cancel"));
                if (answer != "convert") return await CancelSaveAsync(doc);
                output = LineEndings.Convert(text, doc.LineEnding);
                convertedMixed = true;
            }
        }
        else
        {
            output = LineEndings.Convert(text, doc.LineEnding);
        }

        if (doc.HasDecodingErrors)
        {
            var answer = await AskAsync("Save file",
                $"“{doc.DisplayName}” contained bytes that couldn't be read as {doc.Encoding.DisplayName()}; they are shown as � and will be saved that way.",
                new DialogButton("save", "Save anyway"), new DialogButton(DialogRequest.Cancel, "Cancel", true));
            if (answer != "save") return await CancelSaveAsync(doc);
        }

        var encoding = doc.Encoding;
        var bad = Encodings.FindUnrepresentable(text, encoding);
        if (bad is not null)
        {
            var (line, column) = Search.GetPosition(text, bad.FirstIndex);
            var replacement = encoding == TextEncoding.Windows1252 ? "“?”" : "“�”";
            var answer = await AskAsync("Some characters can't be saved",
                $"{bad.Count:N0} {(bad.Count == 1 ? "character" : "characters")} can't be represented in {encoding.Description()} " +
                $"and would be replaced with {replacement}. The first one is at Ln {line}, Col {column}.",
                new DialogButton("utf8", "Save as UTF-8", true), new DialogButton("anyway", "Save anyway"),
                new DialogButton(DialogRequest.Cancel, "Cancel"));
            if (answer == "utf8") encoding = Encodings.FindUnrepresentable(text, TextEncoding.Utf8) is null ? TextEncoding.Utf8 : TextEncoding.Utf16Le;
            else if (answer != "anyway") return await CancelSaveAsync(doc);
        }

        var bytes = Encodings.Encode(output, encoding, doc.OmitBom && encoding == doc.Encoding);
        return new PreparedSave(bytes, version, encoding, convertedMixed);
    }

    private async Task<PreparedSave?> CancelSaveAsync(NotepadDocument doc)
    {
        await Editor.ReleaseExtractAsync(doc.Id);
        return null;
    }

    private async Task CompleteSaveAsync(NotepadDocument doc, PreparedSave prepared, long? lastModified, string? newName)
    {
        if (prepared.Encoding != doc.Encoding)
        {
            doc.Encoding = prepared.Encoding;
            doc.OmitBom = false;
        }

        if (prepared.ConvertedMixed)
        {
            doc.HasMixedLineEndings = false;
            doc.OriginalMixedText = null;
        }

        doc.FormatModified = false;
        doc.HasDecodingErrors = false;
        var shownBefore = doc.DisplayName;
        // Saved: from now on the tab shows the file's name, not the first words of the text.
        doc.IsUntitled = false;
        if (lastModified is > 0)
        {
            doc.FileLastModified = lastModified;
            doc.DismissedExternalChange = null;
        }

        if (!string.IsNullOrEmpty(newName)) doc.Name = newName;
        if (doc.DisplayName != shownBefore) await Editor.RenameDocumentAsync(doc.Id, doc.DisplayName);

        await Editor.MarkSavedAsync(doc.Id, prepared.Version);
        Docs.NotifyChanged();
    }

    private async Task SaveAllAsync()
    {
        await SyncModifiedAsync();
        foreach (var doc in Docs.Documents.Where(d => d.IsModified).ToList())
        {
            if (Docs.Find(doc.Id) is null) continue;
            if (!doc.HasFileHandle) await SwitchToAsync(doc.Id);
            if (!await SaveAsync(doc)) break;
        }
    }

    // ---- Encodings and line endings ----------------------------------------------------------

    private void SetEncoding(NotepadDocument doc, TextEncoding encoding)
    {
        if (doc.Encoding == encoding) return;
        doc.Encoding = encoding;
        doc.OmitBom = false;
        doc.FormatModified = true;
        Docs.NotifyChanged();
        ShowInfo($"“{doc.DisplayName}” will be saved as {encoding.Description()} the next time you save it.", InfoKind.Info, autoDismiss: true);
    }

    private void SetLineEnding(NotepadDocument doc, LineEnding ending)
    {
        if (doc.LineEnding == ending && !doc.HasMixedLineEndings) return;
        doc.LineEnding = ending;
        doc.HasMixedLineEndings = false;
        doc.OriginalMixedText = null;
        doc.FormatModified = true;
        Docs.NotifyChanged();
        ShowInfo($"Line endings will be saved as {ending.DisplayName()}.", InfoKind.Info, autoDismiss: true);
    }

    private async Task ReopenWithEncodingAsync(NotepadDocument doc, TextEncoding encoding)
    {
        await SyncModifiedAsync();
        if (doc.IsModified)
        {
            var answer = await AskAsync("Reopen with encoding", $"Reopening “{doc.DisplayName}” discards your unsaved changes. Continue?",
                new DialogButton("reopen", "Reopen"), new DialogButton(DialogRequest.Cancel, "Cancel", true));
            if (answer != "reopen") return;
        }

        var result = await Files.ReadSourceAsync(doc.Id);
        if (!result.Ok || result.Bytes is null)
        {
            ShowInfo($"“{doc.DisplayName}” couldn't be read again: {result.Message}", InfoKind.Error);
            return;
        }

        var decoded = Encodings.DecodeAs(result.Bytes, encoding);
        await ApplyReloadedTextAsync(doc, decoded, result.LastModified);
        if (decoded.HasDecodingErrors)
        {
            ShowInfo($"Some bytes aren't valid {decoded.Encoding.DisplayName()} and are shown as �.", InfoKind.Warning);
        }
    }

    private async Task ApplyReloadedTextAsync(NotepadDocument doc, DecodedText decoded, long lastModified)
    {
        var eol = LineEndings.Detect(decoded.Text);
        doc.Encoding = decoded.Encoding;
        doc.OmitBom = decoded.OmitBom;
        doc.LineEnding = eol.Dominant ?? doc.LineEnding;
        doc.HasMixedLineEndings = eol.IsMixed;
        doc.OriginalMixedText = eol.IsMixed ? decoded.Text : null;
        doc.HasDecodingErrors = decoded.HasDecodingErrors;
        doc.FormatModified = false;
        if (lastModified > 0) doc.FileLastModified = lastModified;
        doc.DismissedExternalChange = null;
        await Editor.SetTextAsync(doc.Id, LineEndings.Normalize(decoded.Text), saved: true);
        Docs.NotifyChanged();
    }

    // ---- External changes --------------------------------------------------------------------

    private async Task CheckExternalChangeAsync(NotepadDocument doc)
    {
        if (!doc.HasFileHandle || doc.FileLastModified is not { } known || AnyModalOpen) return;
        var info = await Files.GetFileInfoAsync(doc.Id);
        if (info is null || info.LastModified <= known || doc.DismissedExternalChange == info.LastModified) return;

        doc.DismissedExternalChange = info.LastModified;
        ShowInfo($"“{doc.DisplayName}” was changed by another program.", InfoKind.Warning, actions:
        [
            new InfoAction("Reload", () => ReloadFromDiskAsync(doc)),
            new InfoAction("Keep my version", () => Task.CompletedTask),
        ]);
        StateHasChanged();
    }

    private async Task ReloadFromDiskAsync(NotepadDocument doc)
    {
        if (Docs.Find(doc.Id) is null) return;
        await SyncModifiedAsync();
        if (doc.IsModified)
        {
            var answer = await AskAsync("Reload", $"Reloading “{doc.DisplayName}” discards your unsaved changes. Continue?",
                new DialogButton("reload", "Reload"), new DialogButton(DialogRequest.Cancel, "Cancel", true));
            if (answer != "reload") return;
        }

        var result = await Files.ReadSourceAsync(doc.Id);
        if (!result.Ok || result.Bytes is null)
        {
            ShowInfo($"“{doc.DisplayName}” couldn't be read: {result.Message}", InfoKind.Error);
            return;
        }

        await ApplyReloadedTextAsync(doc, Encodings.DecodeAuto(result.Bytes, Settings.Current.DefaultEncoding), result.LastModified);
    }

    // ---- Find and replace ----------------------------------------------------------------

    private SearchOptions FindOptions => new(matchCase, wrapAround);

    private async Task OpenFindAsync(bool replace)
    {
        var doc = Docs.Active;
        if (doc is not null)
        {
            // Like Notepad, a short single-line selection becomes the search text.
            var state = await Editor.GetStateAsync(doc.Id);
            if (state is { SelectedLength: > 0 and <= 256 })
            {
                var (text, _) = await Editor.GetTextAsync(doc.Id);
                var start = Math.Min(state.SelectionStart, state.SelectionEnd);
                var selected = text.Substring(start, Math.Min(state.SelectedLength, text.Length - start));
                if (!selected.Contains('\n')) findText = selected;
            }
        }

        findOpen = true;
        replaceMode = replace;
        StateHasChanged();
        await Task.Yield();
        if (findPanel is not null)
        {
            if (replace && !string.IsNullOrEmpty(findText)) await findPanel.FocusReplaceAsync();
            else await findPanel.FocusFindAsync();
        }
    }

    private async Task CloseFindAsync()
    {
        findOpen = false;
        findStatus = null;
        incrementalSearch?.Cancel();
        await Editor.ClearHighlightAsync();
        await Editor.FocusAsync();
    }

    private async Task OnReplaceModeChangedAsync(bool value)
    {
        replaceMode = value;
        StateHasChanged();
        await Task.Yield();
        if (value && findPanel is not null) await findPanel.FocusReplaceAsync();
    }

    private async Task OnMatchCaseChangedAsync(bool value)
    {
        matchCase = value;
        await UpdateFindCountAsync();
    }

    private async Task OnFindTextChangedAsync(string value)
    {
        findText = value;
        incrementalSearch?.Cancel();
        var cts = incrementalSearch = new CancellationTokenSource();
        try
        {
            await Task.Delay(200, cts.Token);
        }
        catch (TaskCanceledException)
        {
            return;
        }

        // Incremental search: look from the start of the current selection so typing extends the match.
        var match = await FindCoreAsync(forward: true, fromSelectionStart: true, focusEditor: false);
        if (match is { Wrapped: true }) findStatus = findStatus?.Replace(" · wrapped around", "", StringComparison.Ordinal);
        StateHasChanged();
    }

    private Task FindFromPanelAsync(bool forward) => FindCoreAsync(forward, fromSelectionStart: false, focusEditor: false);

    private async Task FindAsync(bool forward, bool fromPanel)
    {
        if (string.IsNullOrEmpty(findText))
        {
            await OpenFindAsync(replace: false);
            return;
        }

        await FindCoreAsync(forward, fromSelectionStart: false, focusEditor: !findOpen && !fromPanel);
    }

    private async Task<SearchMatch?> FindCoreAsync(bool forward, bool fromSelectionStart, bool focusEditor)
    {
        var doc = Docs.Active;
        if (doc is null) return null;
        if (string.IsNullOrEmpty(findText))
        {
            findStatus = null;
            await Editor.ClearHighlightAsync();
            return null;
        }

        var state = await Editor.GetStateAsync(doc.Id);
        if (state is null) return null;
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var selStart = Math.Min(state.SelectionStart, state.SelectionEnd);
        var selEnd = Math.Max(state.SelectionStart, state.SelectionEnd);

        var match = forward
            ? Search.FindNext(text, findText, fromSelectionStart ? selStart : selEnd, FindOptions)
            : Search.FindPrevious(text, findText, selStart, FindOptions);

        if (match is null)
        {
            var total = Search.CountMatches(text, findText, matchCase);
            findStatus = total == 0
                ? $"Can't find “{Truncate(findText)}”"
                : $"No more results. Turn on Wrap around to continue from the {(forward ? "beginning" : "end")}.";
            if (total == 0) await Editor.ClearHighlightAsync();
            if (!findOpen) ShowInfo(findStatus, InfoKind.Info, autoDismiss: true);
            return null;
        }

        await Editor.SelectRangeAsync(doc.Id, match.Index, match.Index + match.Length, focusEditor);
        var count = Search.CountMatches(text, findText, matchCase);
        var ordinal = Search.MatchOrdinal(text, findText, match.Index, matchCase);
        findStatus = $"{ordinal:N0} of {count:N0}{(match.Wrapped ? " · wrapped around" : "")}";
        return match;
    }

    private async Task UpdateFindCountAsync()
    {
        if (Docs.Active is not { } doc || string.IsNullOrEmpty(findText)) return;
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var count = Search.CountMatches(text, findText, matchCase);
        findStatus = count == 0 ? $"Can't find “{Truncate(findText)}”" : $"{count:N0} {(count == 1 ? "match" : "matches")}";
    }

    private async Task ReplaceAsync()
    {
        var doc = Docs.Active;
        if (doc is null || string.IsNullOrEmpty(findText)) return;
        var state = await Editor.GetStateAsync(doc.Id);
        if (state is null) return;
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var start = Math.Min(state.SelectionStart, state.SelectionEnd);
        var end = Math.Max(state.SelectionStart, state.SelectionEnd);

        if (Search.IsMatch(text, start, end, findText, matchCase))
        {
            // One undoable edit; then move on to the next match.
            await Editor.ReplaceRangeAsync(doc.Id, start, end, replaceText, selectReplacement: false);
            if (findPanel is not null) await findPanel.FocusReplaceAsync();
        }

        await FindCoreAsync(forward: true, fromSelectionStart: false, focusEditor: false);
    }

    private async Task ReplaceAllAsync()
    {
        var doc = Docs.Active;
        if (doc is null || string.IsNullOrEmpty(findText)) return;
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var result = Search.ReplaceAll(text, findText, replaceText, matchCase);
        if (result.Count == 0)
        {
            findStatus = $"Can't find “{Truncate(findText)}”";
            return;
        }

        // The whole operation is one undoable edit covering the first through last match.
        await Editor.ReplaceRangeAsync(doc.Id, result.SegmentStart, result.SegmentEnd, result.Replacement, selectReplacement: false);
        if (findPanel is not null) await findPanel.FocusReplaceAsync();
        findStatus = $"Replaced {result.Count:N0} {(result.Count == 1 ? "occurrence" : "occurrences")}";
    }

    private static string Truncate(string value) => value.Length > 40 ? value[..40] + "…" : value;

    // ---- Go to line ------------------------------------------------------------------------

    private async Task OpenGoToLineAsync(NotepadDocument doc)
    {
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var state = await Editor.GetStateAsync(doc.Id);
        goToLine = (state?.Line ?? 1, Search.CountLines(text));
    }

    private async Task GoToLineAsync(int line)
    {
        goToLine = null;
        var doc = Docs.Active;
        if (doc is null) return;
        var (text, _) = await Editor.GetTextAsync(doc.Id);
        var offset = Search.GetLineStart(text, line);
        StateHasChanged();
        await Task.Yield();
        if (offset >= 0) await Editor.SelectRangeAsync(doc.Id, offset, offset, focusEditor: true);
    }

    private async Task CloseGoToLineAsync()
    {
        goToLine = null;
        StateHasChanged();
        await Task.Yield();
        await Editor.FocusAsync();
    }

    // ---- Settings --------------------------------------------------------------------------

    private async Task UpdateSettingsAsync(Action<NotepadSettings> change)
    {
        await Settings.UpdateAsync(change);
        await ApplySettingsAsync();
    }

    private async Task ApplySettingsAsync()
    {
        await Editor.ApplyOptionsAsync(EditorOptions.From(Settings.Current, RecoveryActive));
        // Turning recovery off removes what was stored for this window.
        if (!Settings.Current.SessionRecovery) await Session.ClearCurrentAsync();

        if (RecoveryActive)
        {
            await Files.PersistHandlesAsync(env.Session);
            SaveSession();
        }

        StateHasChanged();
    }

    private async Task CloseSettingsAsync()
    {
        settingsOpen = false;
        StateHasChanged();
        await Task.Yield();
        await Editor.FocusAsync();
    }

    private async Task ClearSessionDataAsync()
    {
        await Session.ClearAllAsync();
        foreach (var closed in Docs.ClosedDocuments.ToList()) await Files.DetachAsync(closed.Id);
        await Editor.ForgetAllClosedAsync();
        Docs.ClearClosed();
        if (RecoveryActive)
        {
            // Current tabs are written again so a refresh still restores them.
            await Editor.PersistAllAsync();
            await Files.PersistHandlesAsync(env.Session);
            await Session.SaveNowAsync(Docs.ToSession());
        }
    }

    // ---- Dialog helpers ------------------------------------------------------------------

    private sealed class SaveChangesRequest(string name)
    {
        public string Name { get; } = name;
        public TaskCompletionSource<SaveChangesDialog.SaveChoice> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed record RenameRequest(string Title, string Field, string Submit, string Initial, string? Help)
    {
        public TaskCompletionSource<string?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private async Task<SaveChangesDialog.SaveChoice> AskSaveChangesAsync(NotepadDocument doc)
    {
        var request = saveChanges = new SaveChangesRequest(doc.DisplayName);
        StateHasChanged();
        var choice = await request.Completion.Task;
        saveChanges = null;
        StateHasChanged();
        await Task.Yield();
        return choice;
    }

    private async Task<string> AskAsync(string title, string message, params DialogButton[] buttons)
    {
        var request = dialog = new DialogRequest { Title = title, Message = message, Buttons = buttons, IsAlert = true };
        StateHasChanged();
        var result = await request.Completion.Task;
        dialog = null;
        StateHasChanged();
        await Task.Yield();
        return result;
    }

    private async Task<string?> AskNameAsync(RenameRequest request)
    {
        rename = request;
        StateHasChanged();
        var result = await request.Completion.Task;
        rename = null;
        StateHasChanged();
        await Task.Yield();
        return result;
    }

    // ---- Info bar --------------------------------------------------------------------------

    private enum InfoKind { Info, Warning, Error }

    private sealed record InfoAction(string Label, Func<Task> Run);

    private sealed record InfoMessage(int Id, string Text, InfoKind Kind, IReadOnlyList<InfoAction> Actions);

    private int nextInfoId;

    private void ShowInfo(string text, InfoKind kind, bool autoDismiss = false, IReadOnlyList<InfoAction>? actions = null)
    {
        infos.RemoveAll(i => i.Text == text);
        var info = new InfoMessage(++nextInfoId, text, kind, actions ?? []);
        infos.Add(info);
        if (infos.Count > 3) infos.RemoveAt(0);
        if (autoDismiss || (kind == InfoKind.Info && info.Actions.Count == 0)) _ = DismissLaterAsync(info);
    }

    private async Task DismissLaterAsync(InfoMessage info)
    {
        await Task.Delay(TimeSpan.FromSeconds(6));
        if (infos.Remove(info) && !disposed) StateHasChanged();
    }

    private void DismissInfo(InfoMessage info) => infos.Remove(info);

    private async Task RunInfoActionAsync(InfoMessage info, InfoAction action)
    {
        infos.Remove(info);
        await action.Run();
    }

    private static string FormatSize(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / (1024.0 * 1024.0):0.#} MB"
        : $"{bytes / 1024.0:0.#} KB";
}
