# SotoExplorer — Development progress

Status as of 2026-12-16. Version 1 (read-only) is feature-complete. This document tracks the
milestones, the decisions made along the way and what is still open.

## Milestones

| Phase | Scope | Status |
| --- | --- | --- |
| 1. Read-only foundation | `IReadOnlyFileSystem`, `fs.js`/`db.js`, read-mode picker, multiple locations, permission restore/reconnect/relocate, snapshot fallback, listing with progressive metadata | Done |
| 2. Keyboard navigation | Command registry (about 145 commands), context-aware dispatcher, focus regions (`F6`), history per tab and pane, address bar with autocomplete, command palette, shortcut reference, shortcut editor with conflict detection | Done |
| 3. Bookmarks and workspace | Bookmarks (folders, files, searches) with categories, pinning (`Alt+1…9`), startup location, manager; recent/frequent history; tabs (new, close, duplicate, reorder, close others/all, reopen); workspace restore | Done |
| 4. Fast search | Filter, subtree and all-locations search; operators; fuzzy matching; metadata index (bounded walker, cancellation, progress, persistence, staleness, exclusions); Quick Open; benchmarks | Done |
| 5. Previews | Quick Look and preview pane: text/code with line numbers, find, wrap, font size, light highlighting; images with zoom/fit/dimensions; PDF; audio/video (no autoplay); CSV table; safe handling of HTML/SVG | Done |
| 6. Advanced exploration | Column view, dual pane, folder analysis, smart locations and saved searches, content search, developer tools (project markers, extension summary, copy variants, open copy in Notepad), Vim mode | Done |
| 7. Verification and polish | Unit, component and browser tests; benchmarks; workflow evaluation; screenshots; security and code review; documentation | Done (see open items) |

## Test status

| Suite | Count | Result |
| --- | ---: | --- |
| xUnit + bUnit (`dotnet test SotoLabs.slnx`) — whole solution, including 1,991 tests of which the SotoExplorer ones are under `tests/SotoLabs.Tests/Explorer/` (Core, Components, Search, Preview) | 1,991 | All pass |
| Playwright end-to-end (`scripts/e2e.sh`) — 22 SotoExplorer tests in `tests/e2e/explorer-*.test.js` plus 44 existing Notepad/site tests | 66 | All pass on two consecutive full runs after the final merge |
| Keyboard workflows A–H (`tests/e2e/bench/explorer-workflows.js`) | 8 | All pass, 0 write attempts |

## Architectural decisions

1. **Feature folder inside the existing app** (`src/SotoLabs/Explorer`), like Notepad, instead of a
   separate project: shares the layout, navigation, deployment and test project.
2. **Handles stay in JavaScript; C# sees `(rootId, relativePath)`.** Avoids serializing handles,
   keeps absolute paths unknowable, and makes path validation testable in C#.
3. **Packed interop** for listings and walks (`\0`-joined names + one `Float64Array`), so the cost
   of crossing from JavaScript to .NET grows with bytes, not with the number of objects (decoding
   10,000 walked entries measured 11 ms).
4. **Built-in `Virtualize` over QuickGrid.** QuickGrid's selection and keyboard model did not fit a
   file list (range selection, type-ahead, cursor vs. selection); a custom row renderer with
   `Virtualize` gave full control with no extra dependency.
5. **Keyboard dispatch in JavaScript, commands in .NET.** `keys.js` matches bindings synchronously so
   it can `preventDefault` before the browser acts; .NET owns the registry and executes commands.
6. **No Web Worker yet.** Walks are I/O-bound and already cooperative (pull-based batches); the
   in-memory index operations measured 14–160 ms for 10k–100k entries. A worker is on the roadmap
   for very large indexes.
7. **Index stores metadata only, auto-built for new locations** (can be turned off), because Quick
   Open without an index can only find folders already visited — the most common surprise in testing.
8. **Linear-time regex** (`RegexOptions.NonBacktracking`) for content search, with a short timeout
   fallback, so user patterns cannot freeze the single-threaded runtime.
9. **Honest metadata and coverage.** Only browser-provided fields are shown; every search reports how
   each location was covered; excluded folders are labelled, never silently counted as empty.
10. **Test double for the picker.** E2E tests serve OPFS directories through a mocked
    `showDirectoryPicker` that records any write attempt; the real OS picker is documented as untested.

## Defects found and fixed during verification

- Interop array spreading broke the binding table (`bindings is not iterable`).
- Formatting a `+` shortcut crashed the help dialog.
- Palette could highlight a disabled item at either end of the list.
- Context menu could keep a highlight past the end of a shorter list.
- Text-direction control characters could disguise a file's extension.
- Folder properties silently excluded files whose size could not be read.
- Walk results could contain `..`/empty segments that appeared to escape the root.
- Corrupted stored settings or bookmarks (nulls) crashed loading.
- History eviction could drop the item just visited.
- Bare modifiers were accepted as shortcuts; Shift + non-ASCII keys could never fire.
- Invert selection selected a range instead of inverting.
- Type-ahead continued across folders; letters and Enter typed while a folder loaded were lost.
- Quick Open moved focus away from the Quick Look it had just opened.
- New bookmarks were not reachable with `Alt+1…9` until pinned by hand (now pinned by default).
- Flaky search test (race between starting a search and subscribing to it).
- Letters typed immediately after `Ctrl+Shift+H`/`Ctrl+F`/`Ctrl+K`/`Ctrl+L` could land in
  type-to-find before focus reached the field (the first letter of a query was lost); they are now
  held and delivered to the field in order.
- Enter pressed right after `Ctrl+Shift+H` could have its focus move to the results undone by the
  search box's own (later) focus request; stale focus requests are now ignored.
- `Ctrl+L` pressed right after an address-bar navigation could be closed again when that
  navigation finished and moved focus to the list.
- With "Restore tabs" off, the start view said "No locations" although saved locations existed.

## Open items

- **Search cancel latency:** cancelling takes effect after the folder currently being read finishes
  its metadata reads (about 3 s in a test with reads slowed to 1.5 s per file).

- Manual verification with the real OS picker and permission prompts in Chrome and Edge (Windows,
  macOS) — cannot be automated.
- Firefox and Safari snapshot-mode testing.
- Screen-reader audit.
- Quick Open and folder-filter per-keystroke cost at very large sizes (see
  [performance](performance.md)).
- Timed comparison against Windows File Explorer and Finder was not done; no superiority is claimed.
