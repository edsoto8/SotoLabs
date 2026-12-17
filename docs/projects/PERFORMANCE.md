# Projects: performance

The target from the specification: **20 workspaces, 100 boards, and a board with 30 lists and 1,000
cards** should stay usable.

All numbers below were measured on 2026-12-16 in a Linux container with 4 vCPUs (Intel Xeon @ 2.10 GHz).
They are single runs, not averages, so read them as orders of magnitude. A typical laptop is faster.

## In the browser (end to end)

Test: `tests/SotoLabs.Projects.E2E/tests/performance.spec.ts` (`npm run test:perf`).

- **Build:** the published Release build (WebAssembly, not AOT), served like GitHub Pages.
- **Browser:** headless Chromium, 1440×900.
- **Data:** a generated full backup with 20 workspaces and 100 boards: 99 boards with 5 lists and 4 cards
  each, plus "Big board" with 30 lists and 1,000 cards. That is 1,396 cards in total, with labels,
  priorities, dates, checklists and Markdown descriptions.
- **Output:** results are written to `test-results/performance.json`.

| Operation (time until the result is visible) | ms |
|---|---|
| Import preview of the backup (parse, migrate, sanitize, count) | 1,121 |
| Replace all data and save everything to IndexedDB | 1,304 |
| Reload the app with all data (start-up incl. loading IndexedDB) | 1,451 |
| Open the 1,000-card board | 1,201 |
| Drop a dragged card on the next list (release → card shown in its new place) | 229 |
| Open a card's dialog and close it again | 482 |
| Keyword filter on 1,000 cards (type a word → "143 of 1000 cards match") | 583 |
| Clear all filters (1,000 cards shown again) | 678 |
| Global search across all boards | 565 |
| Switch to Table view (1,000 rows sorted, first 100 rendered) | 389 |
| Switch to Calendar view | 94 |
| Switch to Dashboard view | 108 |
| Switch to Timeline view | 141 |
| Switch back to the Kanban board (all 1,000 cards rendered) | 623 |
| Undo the card move | 202 |

Except opening the board (about 1.2 s), every operation on the 1,000-card board completes in under a
second. The slowest operations are the ones that render all 1,000 cards from scratch (opening the board, clearing a filter, switching back from
another view, at about 0.6–1.2 s). Single changes such as dropping a card or undoing a move re-render only
the affected cards (`CardTile.ShouldRender`), at about 0.2 s.

## In .NET (core logic)

Test: `tests/SotoLabs.Projects.Tests/PerformanceTests.cs` (runs with the normal unit tests and fails if
the whole scenario takes more than 30 s).

| Operation | ms |
|---|---|
| Create 20 workspaces | 60 |
| Create 100 boards (5 lists each) | 97 |
| Add 25 lists to the big board (one step) | 12 |
| Create 1,000 cards with 2 checklists × 5 items each, plus ~19,000 activity entries (one step) | 360 |
| Move 100 cards (100 undo steps) | 46 |
| Filter 1,000 cards (10 times) | 41 |
| Global search for "zebra" (10 times) | 69 |
| Undo 100 moves / redo 100 moves | 25 / 5 |
| Edit one card title | 2.9 |
| Collect the changes to save after one edit | 0.2 |
| Serialize everything / deserialize and load everything | 69 / 124 |

## What keeps it fast

- **Incremental saves:** only changed records are written, in one IndexedDB transaction, debounced by
  250 ms. One card edit writes one card record.
- **Indexes:** cards by list and lists by board are cached in the store. Each cache is rebuilt only when
  its entity kind changes.
- **Rendering:** `@key` on lists and cards, and `ShouldRender` on card tiles.
- **Views:** the Table view renders 100 rows at first, with "Show 100 more" and "Show all" buttons. The
  Calendar and Timeline views only build the period on screen.
- **Undo steps:** each step stores only the entities it touched, not a copy of everything.

## Ideas if more speed is needed

- Virtualize long lists (Blazor `Virtualize`) so a 1,000-card board renders only the visible cards. This
  needs the drag-and-drop code to work with rows that come and go.
- Build with AOT (`RunAOTCompilation`) for faster .NET code, at the cost of a larger download.
