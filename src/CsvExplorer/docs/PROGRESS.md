# Progress log

Status: **all milestones complete.** 154 unit tests and 24 end-to-end tests pass, the TypeScript
check and build are clean, the .NET build has 0 warnings, and `npm audit` reports 0
vulnerabilities.

| Milestone | Scope | Status |
| --- | --- | --- |
| M1 Foundation | Vite + Preact + TypeScript app, layout, themes, parsing and type inference, import dialog, parse worker, Blazor page and nav, Pages workflow | ✅ |
| M2 Data explorer | Virtual grid, multi-sort, resize, reorder, hide and pin, selection and copy, search, typed AND/OR filters, export (CSV, TSV, JSON, XLSX, clipboard, spreadsheet-safe) | ✅ |
| M3 Analytics | Dataset overview, column profiler (all or filtered rows), group by, pivot with totals and export | ✅ |
| M4 Charts | Seven chart types, suggestions, date bucketing, "Other" slices, a data-table view, PNG export, colour-blind-safe palette in light and dark | ✅ |
| M5 SQL workspace | SQLite WebAssembly in a lazy-loaded worker, CodeMirror editor with autocomplete, examples, history, cancel, helpful errors, result export | ✅ |
| M6 Transformations | 12 step types, safe expression language for calculated columns, preview, undo, redo and reset | ✅ |
| M7 Quality | Unit and e2e tests, two benchmarks, an independent code review with fixes, screenshots, documentation | ✅ |

## M1 Foundation

- The app lives in `src/CsvExplorer` and builds into the Blazor app's `wwwroot/apps/csv-explorer`.
  `docs/ARCHITECTURE.md` explains why it is a separate front end embedded in an iframe.
- Columnar data model: raw strings, a missing-value mask and parsed numbers per column. Views are
  arrays of row indices, so filters and sorts never copy data.
- Detection of the delimiter, header row, encoding (UTF-8 or Windows-1252) and column types,
  including whether dates are day/month or month/day.
- Parsing runs in a worker for large inputs, with progress and cancel.
- A Content-Security-Policy blocks all outside network access.
- Fixed while building: Preact 11 no longer adds `px` to numeric inline styles, so the grid
  collapsed to one row. A small `options.vnode` hook (`src/ui/styleUnits.ts`) restores the old
  behaviour.

## M2 Data explorer

- The grid renders only the visible rows and columns. It supports keyboard navigation, range
  selection, row selection, copy as TSV, sticky pinned columns, and drag to resize or reorder.
- Filters are typed by column (text, number, date, boolean, empty). Search covers all visible
  columns.
- Export scope can be all, filtered or selected rows, and visible or all columns. Spreadsheet-safe
  mode is on by default.
- Export, the grid, search and filters are covered by e2e tests, including the exact CSV output.

## M3 Analytics

- The overview cards and the profile report cover numbers (percentiles and a histogram), text
  (top values and lengths), dates and booleans.
- Group by supports several keys and aggregations. Pivot has row, column and grand totals, renders
  up to 2,000 rows and exports all of them.

## M4 Charts

- Chart.js loads only when the Charts tab is opened.
- Colours come from a validated categorical palette (CSS variables, light and dark).
- Fixed while building:
  - Category axes showed index numbers instead of labels.
  - Suggestions picked Unit Price over Amount; measure words now have a priority order.
  - Value axes lacked thousands separators.

## M5 SQL workspace

- The SQLite worker is created on first use and loads the dataset as table `dataset`.
- Loading at 500,000 rows went from 12.3 s (row-by-row inserts) to 9.0 s (multi-row `INSERT`) to
  6.3 s (JSON batches read with `json_each()`). See `docs/BENCHMARKS.md`.
- Errors get plain-language hints, for example quote column names with spaces, use single quotes
  for text, and the table is called `dataset`.

## M6 Transformations

- Steps replay from the original import, so undo, redo and reset are exact.
- The expression language has a tokenizer, a recursive-descent parser and an interpreter, with no
  `eval` or `Function`. It has 37 functions, a length limit and a nesting limit. Input such as
  `constructor`, `__proto__` or `toString()` is rejected with a clear message, and text such as
  `"alert(1)"` stays plain text.

## M7 Quality

- **Tests:** 154 unit tests (Vitest) and 22 e2e tests (Playwright, Chromium) against the
  production build.
- **Benchmarks:** `npm run bench` (engines) and `npm run bench:browser` (real UI). Results are in
  `docs/BENCHMARKS.md`.
- **Independent code review** by a separate reviewer agent. Every finding was fixed and has a
  regression test (`tests/unit/regressions.test.ts`, and e2e where it is UI behaviour):
  1. Split column overflowed the stack on large data (`Math.max(...array)`).
  2. Copying from the grid crashed after hiding a column while a range was selected.
  3. Column ids could be reused after a reset, so stale settings attached to a new column.
  4. Copying from the grid ignored spreadsheet-safe mode.
  5. Group-by keys could collide, for example the text `#5` with the number 5.
  6. Blank values were dropped from single-column files.
  7. The preview cut a UTF-8 character in half, which made detection choose Windows-1252.
  8. Counting duplicate rows blocked the main thread for about 0.8 s at 500,000 rows. It now runs
     in chunks.
  9. SQL statements that changed data (`UPDATE`, `DELETE`…) carried over into later queries. The
     SQL copy is now rebuilt.
  10. Smaller fixes:
      - The selected-rows count in the export dialog did not match what was exported.
      - A cancelled import could clear the busy state of the import that replaced it.
      - Shift+click range selection used a stale anchor after the data changed.
- **Screenshots:** eight images in `docs/screenshots`, produced by `scripts/screenshots.cjs`.
- **Docs:**
  - `README.md` (features, development, privacy, limitations).
  - `docs/ARCHITECTURE.md`, `docs/BENCHMARKS.md`, and this file.
  - The SotoLabs root README and home-page catalog.

## Follow-up: record view

- A **Record view** toggle in the explorer bar shows rows as cards in a panel beside the grid:
  - Each card lists the row's fields.
  - Cards are virtualised and all the same height, so scrolling stays smooth at any size.
  - Very long views are split into 2,000-record segments to stay under browser height limits.
- The grid and the panel share a "current record":
  - Selecting a row shows its card.
  - Moving through the cards (↑ ↓, Page Up/Down, Home/End, buttons or clicks) outlines the row in
    the grid and scrolls or turns the page to it.
  - Enter or double-click on a cell opens the record view.
- The setting is remembered (preference only; no data is stored).
- Covered by two new e2e tests; `docs/screenshots/09-record-view.png` shows it.
