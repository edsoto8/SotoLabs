# SotoExplorer — Architecture

SotoExplorer is a keyboard-first, **read-only** file explorer at `/explorer` in the SotoLabs Blazor
WebAssembly app. It follows the same structure as Notepad: a feature folder with models, services
and components, a full-window page using `FullscreenLayout`, and small ES modules for browser APIs.

```
src/SotoLabs/
├── Pages/ExplorerPage.razor(.cs/.css)      page: wires components, commands and services
├── Explorer/
│   ├── Models/      FileEntry, EntryPath, FileKinds, MountedLocation, Bookmark, PaneState,
│   │                NavigationHistory, ExplorerTab, SearchQuery, SearchResult, ExplorerSettings, ...
│   ├── Services/    IReadOnlyFileSystem, BrowserFileSystemService, InMemoryFileSystem,
│   │                NavigationService, FuzzyMatcher, EntrySorter, FileSearchService,
│   │                FileIndexService, ContentSearch, QuickOpenService, PreviewService,
│   │                CommandRegistry, KeyboardShortcutService, BookmarkService, HistoryService,
│   │                WorkspaceService, ExplorerSettingsService, ...
│   └── Components/  FileList, DirectoryTree, BreadcrumbBar, CommandPalette, FilePreview,
│                    QuickLookDialog, PreviewPane, ExplorerTabs, StatusBar, ...
└── wwwroot/js/explorer/
    ├── fs.js        directory handles, permissions, snapshot fallback, listing, walking, reading, object URLs
    ├── db.js        IndexedDB: mounts (handles), kv (JSON docs), index (packed metadata)
    ├── keys.js      keyboard dispatcher, focus regions, clipboard, resizers, fullscreen
    └── preview.js   safe text rendering, lightweight highlighting, find-in-preview
```

## Principles

1. **Read-only by construction.** `IReadOnlyFileSystem` has no write members, and `fs.js` only calls
   `entries()`, `getDirectoryHandle()`, `getFileHandle()`, `getFile()`, `queryPermission()`,
   `requestPermission({mode:"read"})` and `isSameEntry()`. Directories are requested with
   `showDirectoryPicker({ mode: "read" })`. A future writable version would add a separate
   `IWritableFileSystem` so existing callers keep their guarantee.
2. **Handles stay in JavaScript.** C# identifies entries by `(rootId, relativePath)` where the
   path is `/`-separated, has no leading/trailing slash, and `""` is the root. `EntryPath.Normalize`
   rejects anything that would climb above the root; `fs.js` re-validates every segment.
3. **Business logic in C#, browser plumbing in JS.** Sorting, filtering, query parsing, fuzzy
   ranking, navigation history, selection, bookmarks and commands are C# and unit-tested against
   `InMemoryFileSystem`. JS does only what needs the browser, and does it in bulk.
4. **Cheap interop.** Entries cross the boundary packed: names joined by `\0`, kinds as a `d`/`f`
   string, sizes/dates as a `Float64Array` viewed as bytes (`byte[]` in .NET). See `PackedEntries`.
5. **Never over-claim.** Only browser-exposed metadata (name, kind, size, last modified) is shown;
   searches report how each location was covered (index / live / skipped) and whether results are
   complete.

## Key flows

- **Mounting**: `fs.pickDirectory()` → handle stored in IndexedDB `mounts` (structured clone) →
  `MountInfo` to C#. On startup `restoreMounts()` reports each handle's permission without prompting;
  "Reconnect" calls `requestPermission` from a click or key press.
- **Listing**: `NavigationService` asks `fs.list` for names/kinds, shows them at once, then loads
  sizes/dates in chunks of 400 (`statListing`). Listings are cached (LRU 64); a cached listing older
  than 3 s is shown immediately and revalidated in the background.
- **Walking** (search, index, analysis): `fs.walkStart/walkNext/walkCancel` — breadth-first, bounded
  concurrency, back-pressure via a bounded buffer, pull-based so cancelling is just "stop pulling".
- **Keyboard**: every action is an `ExplorerCommand` in `CommandRegistry`. `KeyboardShortcutService`
  turns defaults + user overrides into a binding table sent to `keys.js`, which matches key events
  synchronously (so it can `preventDefault`) and invokes the command in .NET. Context comes from the
  focused region (`data-region`).

## Theme variables (shared by all components)

Defined on `.sx-app` for light and dark themes:

| Variable | Use |
| --- | --- |
| `--sx-bg`, `--sx-surface`, `--sx-surface-2` | app background, panels, toolbars/strips |
| `--sx-hover`, `--sx-selected`, `--sx-selected-inactive` | row states |
| `--sx-text`, `--sx-text-2`, `--sx-text-3` | primary, secondary, disabled text |
| `--sx-border`, `--sx-border-strong` | dividers |
| `--sx-accent`, `--sx-accent-text`, `--sx-focus` | accent, text on accent, focus ring |
| `--sx-danger`, `--sx-warning`, `--sx-success` | status colors |
| `--sx-font`, `--sx-mono`, `--sx-font-size`, `--sx-row` | fonts, base size, row height |
| `--sx-shadow`, `--sx-code-bg`, `--sx-mark` | popup shadow, code background, match highlight |
| `--sx-syn-keyword/-string/-comment/-number/-type/-tag/-attr/-punct` | syntax highlighting |
