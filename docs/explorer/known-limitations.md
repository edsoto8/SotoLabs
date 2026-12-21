# File Explorer — Known limitations

## By design (version 1 is read-only)

- No create, rename, move, copy-to, delete, edit, overwrite, permission change, execute or "open with"
  of user files. `F2` shows Properties instead of renaming. Copying puts **names or paths** on the
  clipboard, not files. Downloads and "Open a copy in Notepad" work on copies.

## Imposed by the browser

- **Live folder access needs Chrome or Edge (desktop).** Firefox and Safari can only add a
  *snapshot*: a one-time file list that does not update and is not remembered after a reload.
- **No live folders in embedded browsers.** In VS Code's Simple Browser and other in-app previews the page
  runs in a frame of another origin, where Chromium blocks folder pickers. Only snapshots work there;
  open the page in Chrome or Edge directly for live folders.
- **Permission after reload.** Browsers drop folder permission between sessions; locations show
  "Reconnect" until you allow access again (one click per location, or "Reconnect all"). Browsers only
  show the prompt after a click or key press, so this cannot happen automatically.
- **No change notifications.** The browser does not report changes made by other programs. Press
  `F5` to re-read a folder; cached folders are re-checked in the background after 3 seconds. Indexes
  are flagged stale after 24 hours or when a location's top-level entries change, and must be rebuilt
  to pick up deeper changes.
- **Limited metadata.** Only name, kind, size and last-modified date are available. Created and
  accessed dates, owner, permissions, attributes, symbolic-link targets and the "hidden" attribute on
  Windows are not exposed. "Hidden" means names starting with a dot.
- **No absolute paths.** The browser never reveals where a folder is on disk, so paths are shown
  relative to the location's name.
- **Folder sizes** are not provided by the browser; they are computed by walking the folder
  (Analyze this folder), which takes time on large trees.
- **Reserved shortcuts.** `Ctrl+T`, `Ctrl+W`, `Ctrl+N`, `Ctrl+Tab` (and `⌘` equivalents) are kept by
  the browser outside full screen; `Alt` alternatives are provided.
- **Previews** depend on the browser's decoders and viewers (for example HEIC only in Safari; PDF
  viewer may be disabled by policy). Files the browser cannot decode show a message instead.
- **Storage quota.** Indexes for very large locations use several MB of IndexedDB (about 13 MB per
  100,000 entries). If the quota is exceeded, the index is not saved and the app says so.

## Current implementation

- **Quick Open without an index** only knows bookmarks, history and folders opened this session.
  Auto-indexing of new locations (on by default) avoids this; locations added before that setting
  existed need **Build index** once.
- **Quick Open scales linearly**: ~190 ms per keystroke at 100,000 indexed entries on the test machine
  (see [performance](performance.md)).
- **Content search** reads up to 5,000 files and 1 MB per file by default; larger searches are
  reported as partial. Encodings other than UTF-8/UTF-16 (with BOM) are decoded as UTF-8.
- **Same-name groups** in folder analysis are not duplicate detection: contents are not compared.
- **Snapshots** keep their file list in memory; very large snapshots (hundreds of thousands of files)
  are slow to create and use memory for the session.
- **Text-direction control characters** in names are displayed as `�` (to prevent extension spoofing);
  the real name is used for copying and opening.
- **Several browser tabs** of File Explorer share stored settings and bookmarks but do not sync live;
  the last tab to save wins.
- **Touch and small screens** work but are not optimized; the app targets desktop keyboards and mice.
- **Accessibility** follows ARIA listbox/tree/dialog patterns and full keyboard operation, but it has
  not been audited with a screen reader.

## Known defects

- Cancelling a search waits for the folder currently being read to finish its metadata reads, which
  can take seconds on slow storage.

## Testing gaps

- The real OS folder picker and real permission prompts are **not** exercised by automated tests; the
  end-to-end tests use an OPFS-backed mock of `showDirectoryPicker`.
- Firefox and Safari were not tested; their support in the
  [compatibility matrix](browser-compatibility.md) is based on documented API support.
- Drag-and-drop of folders, PDF/audio/video previews and keyboard lock in full screen are not
  covered by the e2e suite.
- Benchmarks use OPFS and in-memory data, not real disks.
