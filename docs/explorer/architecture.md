# File Explorer — Architecture

File Explorer is a keyboard-first, **read-only** file explorer at `/explorer` in the SotoLabs Blazor
WebAssembly app. It follows the same structure as Notepad: a feature folder with models, services
and components, a full-window page using `FullscreenLayout`, and small ES modules for browser APIs.

```
src/SotoLabs/
├── Explorer/
│   ├── Pages/       ExplorerPage.razor (+ .razor.cs, .Commands.cs, .Search.cs, .Dialogs.cs, .View.cs):
│   │                the /explorer page, split by concern; wires components, commands and services
│   ├── Models/      FileEntry, EntryPath, FileKinds, MountedLocation, Bookmark, PaneState,
│   │                NavigationHistory, ExplorerTab, SearchQuery, SearchResult, ExplorerSettings,
│   │                ExplorerCommand, PaletteItem, ViewOptions
│   ├── Services/    IReadOnlyFileSystem, BrowserFileSystemService, InMemoryFileSystem, PackedEntries,
│   │                NavigationService, MountService, AddressResolver, SidebarModel, FuzzyMatcher,
│   │                EntrySorter, FileSearchService, FileIndexService, ContentSearch, QuickOpenService,
│   │                DirectoryAnalysisService, PreviewService, CsvPreviewParser, CommandRegistry,
│   │                KeyboardShortcutService, ExplorerStateServices (settings, bookmarks, history,
│   │                workspace), KeyValueStore, ExplorerInterop, Format
│   └── Components/  FileView (details/list/grid), ColumnView, Sidebar, AddressBar, CommandPalette,
│                    ContextMenu, SxDialog, PaneBanner, Welcome, PropertiesDialog, HelpDialog,
│                    AnalysisDialog, FilePreview, QuickLookDialog, PreviewPane, HighlightedText,
│                    Thumbnail, Icon
├── Pages/ExplorerBenchmark.razor             /explorer/benchmark: in-browser search/index benchmarks
├── wwwroot/css/explorer.css                  all File Explorer styles (scoped under .sx-app)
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
  focused region (`data-region`). Commands flagged `FocusesInput` (search, address bar, palette)
  make `keys.js` hold letters typed before the .NET round trip moves focus, then insert them into
  the focused field, so fast typing after a shortcut is not lost to type-to-find.

## Page state and rendering

- `ExplorerPage` owns the tabs (`ExplorerTab` → one or two `PaneState`s), the sidebar model and the
  open overlay (palette, Quick Look, context menu or one dialog). Services hold everything that
  outlives a tab: mounts, listings cache, indexes, bookmarks, history, settings.
- Renders are coalesced (`QueueRender`) and child components skip work unless their `RenderKey`
  changed, so a key press re-renders only what it affected. The file list uses `Virtualize`, so a
  folder of 10,000 entries renders only the visible rows.
- Previews are debounced (110 ms) while the selection moves, and object URLs for images, PDFs and
  media are revoked when the preview changes.
- The workspace (tabs, pane locations, scroll and selection) is saved to IndexedDB after navigation
  and on `pagehide`, and restored on load; folder contents are re-read, never cached across reloads.

## Search and indexes

- `SearchQuery` parses words, quoted phrases, negation and operators (`ext:`, `name:`, `path:`,
  `type:`, `size:`, `modified:`). `FileSearchService` runs a query over each location using its index
  when there is one, otherwise a live walk, and records per-location `SearchCoverage` (method, complete
  or not, why). Runs are cancellable and report progress at most every ~100 ms.
- `FileIndexService` stores, per location, packed names/paths/sizes/dates in IndexedDB (no contents),
  built by the same bounded walker, skipping excluded folder names. An index is marked stale after
  24 hours, or when the location's top-level entries no longer match it (the browser offers no change
  notifications, so deeper changes are only noticed by a rebuild). It is rebuilt on request, or at
  startup if the user turned that on. New locations are indexed when they are added unless the user turns that off.
- Content search reads candidate files (after operators narrow them) in batches, skips binary files and
  files over the size limit, matches with a literal matcher or a linear-time regex engine
  (`RegexOptions.NonBacktracking`, falling back to a 200 ms timeout for unsupported constructs), and
  keeps only line snippets in memory.
- `QuickOpenService` ranks candidates from loaded indexes, folders read this session, bookmarks and
  recent/frequent history with `FuzzyMatcher`, boosting by source and usage.

## Extending to write operations later

Version 1 has no write code at all. If a future version adds writes, the intended shape is a separate
`IWritableFileSystem` (and a separate `fs-write.js` module) obtained only after an explicit
`requestPermission({ mode: "readwrite" })` for a specific location, with commands registered in their
own category so they can be disabled wholesale. The read-only API, its tests and the static scan of
`wwwroot/js/explorer` (which fails if a write API appears there) stay unchanged.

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
