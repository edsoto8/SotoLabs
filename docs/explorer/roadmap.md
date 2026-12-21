# File Explorer — Roadmap

Ideas for after version 1, roughly in priority order. Nothing here is implemented.

## Speed

- **Quick Open pre-filter.** A trigram (or first-letter) index over names so each keystroke ranks
  only plausible candidates; target < 30 ms per keystroke at 100,000 entries (now ~190 ms).
- **Faster folder filter.** Profile the ~110 ms per character measured on 10,000 entries; likely
  wins are scoring only visible-range highlights and avoiding a full re-sort per keystroke.
- **Web Worker for walks and indexing.** Move the directory walker and index packing off the main
  thread (handles can be posted to a worker) so very large indexes never block typing.
- **Incremental index refresh.** Re-walk only folders whose listing changed since the last build
  (compare names and modified dates per folder) instead of rebuilding a location.

## Search

- Content-hash duplicate detection (read-only, opt-in, SHA-256 of files that share a size).
- Search history suggestions in the search box; per-location exclusion lists.
- Optional persisted content index for small, user-selected folders (with a clear storage warning).

## Exploration

- Image gallery mode with keyboard zoom and EXIF metadata (read-only parsing).
- Archive browsing (list ZIP contents without extracting).
- Compare two folders side by side (names, sizes, dates) in dual-pane mode.
- Hand off a CSV file to SotoLabs CSV Explorer in one key press.

## Write operations (separate, opt-in)

If ever added, writes would live behind a separate `IWritableFileSystem`, a separate JS module, a
per-location "Allow editing" switch that requests `readwrite` permission explicitly, confirmation for
destructive actions, and an undo log. Version 1's read-only tests would remain unchanged for
locations that stay read-only.

## Quality

- Screen-reader audit (NVDA, VoiceOver) and fixes.
- Manual test pass with the real OS picker on Windows and macOS (Chrome and Edge), and a Firefox /
  Safari snapshot-mode pass.
- Timed comparison of the workflows in the specification against Windows File Explorer and Finder.
