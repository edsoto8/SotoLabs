# Projects: architecture

Projects is a local-first project board (workspaces → boards → lists → cards) that runs entirely in the
browser as part of the SotoLabs Blazor WebAssembly site. There is no server, account or external service:
data lives in the browser's IndexedDB, and light preferences live in LocalStorage.

## Projects (assemblies)

| Project | Kind | What it holds |
|---|---|---|
| `src/SotoLabs.Projects.Core` | .NET class library, no UI or browser dependencies | Models, the `ProjectStore` state container, undo/redo, ordering, services (workspaces, boards, lists, cards, templates, search, filters, automation, recurrence, Markdown, links, view data) and import/export (JSON, Trello, CSV, migrations, sanitizing). |
| `src/SotoLabs.Projects` | Razor class library | Pages, components, the IndexedDB persistence service, UI state, JS interop wrapper, and static assets in `wwwroot/` (`projects.css`, `views.css`, `projects.js`). |
| `src/SotoLabs` | The existing SotoLabs host app | References the Razor library, registers its services (`AddProjectsApp()`), adds its assembly to the router and links it from the nav menu and home page. |
| `tests/SotoLabs.Projects.Tests` | xUnit | Core logic tests. |
| `tests/SotoLabs.Projects.Components.Tests` | xUnit + bUnit | Component rendering and interaction tests. |
| `tests/SotoLabs.Projects.E2E` | Playwright (Node) | End-to-end tests against the published Release build, served like GitHub Pages under `/SotoLabs/`. |

The Core library holds all business rules, so they can be tested quickly without a browser. The Razor
library only renders state and turns user input into service calls. `projects.js` only does work that
needs the browser: IndexedDB, files, clipboard, theme detection, global keyboard handling and pointer-based
drag and drop. It never decides what data means.

## Routes

All routes are relative, so the app works under the GitHub Pages base path (`/<repo>/`).

| Route | Page |
|---|---|
| `projects` | Boards home: starred, recent and per-workspace board tiles |
| `projects/w/{workspaceId}` | Workspace: its boards, archived boards, workspace actions |
| `projects/b/{boardId}` | Board (Kanban, Table, Calendar, Timeline or Dashboard view); `?card={id}` opens a card |
| `projects/archive` (`?board=`) | Archived cards, lists, boards and workspaces |
| `projects/settings` | Theme, storage, limits, backup, import, templates, delete all data |

`ProjectsLayout` wraps every page with the header (create menu, search, save status, undo/redo, theme,
shortcuts), the sidebar, toasts and the confirmation host. When you leave for another SotoLabs page, the
SotoLabs theme and layout come back.

## State: `ProjectStore`

`ProjectStore` (Core/State) is the single source of truth while the app runs. It keeps dictionaries of
workspaces, boards, lists, cards, templates and activity, plus lazily built indexes (cards by list, lists
by board and so on). Each index is invalidated when its entity kind changes.

**Every change goes through `Mutate(label, scope => …)`.** A `ChangeScope`:

- records a "before" snapshot of every entity it touches (`Touch`, `Add`, `Remove`),
- collects domain events (`CardMovedEvent`, `CardCompletedEvent`, …),
- runs the automation engine on those events **inside the same scope**, so one undo reverts both the
  user's change and everything automation did because of it,
- appends activity entries,
- on commit, records an undo step (before/after JSON per entity), marks the entities dirty for
  persistence and raises `Changed` once.

Undo and redo restore the recorded JSON **in place**, onto the same object instances, so components that
hold a reference to a card keep working. Undo depth is configurable (10–200, default 50). The history is
kept in memory only: a reload starts with an empty history.

Activity is append-only and is not part of undo; undoing a change adds no activity entry.

### Ordering

Lists, cards, boards and workspaces have a `double Position`. `Ordering.Place` puts an item between its
new neighbours (midpoint, with step 1024 at the ends) and renumbers a sibling set only when the gaps get
too small. Moving an item to the spot it already holds is a no-op and records nothing. Move indexes are
"final" indexes: the index the item will have, counted without the item itself.

## Persistence: `PersistenceService` + `projects.js`

- **Storage:** IndexedDB database `sotolabs-projects` (version 1) with one object store each for
  `workspaces`, `boards`, `lists`, `cards`, `templates` and `activity` (indexed by `boardId`), `files`
  (attachment bytes and board background images, as Blobs) and `meta` (schema version, settings).
- **Load:** on start, everything is read once (`loadAll`), migrated by `DataMigrator` if the stored schema
  version is older, and loaded into the store.
- **Save:** changes are debounced (250 ms) and written incrementally. Only dirty entities are written, in
  one IndexedDB transaction per batch (`TakeDirty` / `writeBatch`). If a write fails, the batch is put
  back (`ReturnBatch`) and retried, and the header shows "Not saved" with a retry button. The header says
  **Saved** only after the transaction's `oncomplete` fires.
- **Revisions:** every record is stored as `{ id, rev, data }`. A write states the revision it is based on,
  and a write based on a stale revision is refused. This stops one tab from silently overwriting another
  tab's newer change.
- **Several tabs:** after each successful write, a `BroadcastChannel` message tells other tabs what
  changed. A tab with no unsaved changes reloads the changed records right away. A tab with unsaved
  changes saves first and then reloads. A real conflict (both tabs changed the same record within the save
  window) shows a banner offering to load the latest data, so nothing is overwritten silently.
- **Unload:** if changes are pending when the page is closed, the browser's "leave site?" prompt is shown.
- **Persistent storage:** Settings shows whether the browser granted persistent storage and can request
  it (`navigator.storage.persist()`).
- **Preferences** (theme, compact cards, sidebar state, recent boards) are kept in LocalStorage.
  Unsaved card-description drafts are kept there too, under `sotolabs.projects.draft.{cardId}`.

## Rendering and interaction

- Components inherit `ProjectsComponent`, which subscribes to `Store.Changed` and `UiState.Changed`.
- `CardTile` has a `ShouldRender` check, so a change re-renders only the cards it affected. Lists and
  cards use `@key`.
- **Drag and drop** (`projects.js`, `makeSortable`) uses pointer events, so the same code serves mouse,
  pen and touch. A drag starts after the pointer moves 5 px (mouse) or after a 260 ms long press (touch,
  so swipes still scroll). It shows a ghost element and a drop indicator, scrolls the board and lists
  automatically near their edges, and cancels on Escape. On drop, JS reports `(itemId, targetContainerId,
  finalIndex)` to .NET, which performs the move through the store. Every drag action has a keyboard
  equivalent (Shift+arrows) and a menu equivalent (Move…, Sort by…).
- **Keyboard:** a capture-phase key handler in JS routes global shortcuts to .NET, except while you type in
  a text field. Escape is handled as a stack: the innermost open popover closes first, then the topmost
  dialog, then panels.
- **Markdown** (`Core/Services/Markdown.cs`) HTML-encodes everything first and then adds a fixed set of
  formatting tags (headings, bold, italic, strikethrough, code, lists, task lists, quotes, links). Links
  must be `http` or `https` and get `rel="noopener noreferrer nofollow"`. No raw HTML from user
  data is ever rendered.

## Automation and recurring cards

- `AutomationEngine` runs deterministic board rules ("when a card enters list X, mark it complete", etc.).
  Each rule fires at most once per card per user action, and at most 100 rule firings run per action, so
  loops are impossible.
- `RecurrenceService` creates copies of recurring cards. Each occurrence gets a deterministic id (a hash of
  source card and date), so an occurrence can never be created twice, not even by two tabs. Missed
  occurrences produce only the most recent copy.
- Scheduled work (overdue rules, recurring cards) runs when the app opens and then once a minute while it
  is open. **Nothing runs while the app is closed.**

## Import and export

`Core/ImportExport`:

- `ExportService`: full backup (all data, optionally with attachment files as base64), a single board, or
  a single workspace, as versioned JSON (`format: "sotolabs-projects"`, `schemaVersion`). Board cards can
  also be exported as CSV.
- `ImportService.Preview(json)`: parses (with `LenientJson` for small syntax problems), detects the format
  (backup, board, workspace or Trello board export), migrates, **sanitizes** (`Sanitizer`: caps string
  lengths, validates enums, colors and links, drops dangling references) and returns counts and warnings.
  Nothing has been changed at that point.
- `ImportAsCopies`: adds everything with fresh ids into the chosen workspace (one undo step).
- `ReplaceAll`: replaces all data, only after the user types `REPLACE`, with an optional automatic backup
  download first.
- `CsvImport` / `CsvExport`: cards with column mapping and a preview.

## Security and privacy

- No network requests carry project data. There is no analytics, telemetry or third-party script.
- All user and imported text is rendered as text or through the encoding Markdown renderer.
- Attachments: extension allow-list, size limit (default 10 MB, configurable 1–50 MB). Files are stored as
  Blobs and only ever downloaded, or shown as an image or as plain text in the preview. They are never
  executed. SVG previews are drawn onto a canvas and shown as PNGs, so an SVG's script can never run in
  the app's origin, not even when the preview is opened in a new tab. Files restored from a backup get the
  same extension and size checks as uploads.
- Links open in a new tab with `noopener`. Only `http` and `https` links are allowed, and an `href` is
  always the normalized URL, never the raw text.
- Imports never overwrite existing data unless the user explicitly chooses "Replace all" and confirms.
- Logs contain no card content.
