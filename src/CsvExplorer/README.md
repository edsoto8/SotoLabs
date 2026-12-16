# SotoLabs · CSV Explorer

Explore, analyse, query, chart and transform tabular data **entirely in your browser**.
Nothing you import leaves the page: there is no backend, no upload, no analytics, and
dataset contents are never written to storage.

It is served by the SotoLabs site at `/csv-explorer` (inside an iframe) and directly at
`apps/csv-explorer/index.html`.

![Data explorer](docs/screenshots/02-data-explorer.png)

## Features

### Import
- Paste text (`Ctrl+V` anywhere on the page), upload a file, drag and drop, or load a sample:
  sales, employees, or a deliberately messy file.
- Automatic detection of the delimiter (comma, tab, semicolon, pipe), the header row, the encoding
  (UTF-8 or Windows-1252, with a BOM check) and each column's type (number, boolean, date or text).
  Day/month order is worked out from the values.
- The import dialog shows a live preview. You can override the delimiter, header and encoding there,
  and you can change any column's type later.
- Large files are parsed in a Web Worker with a progress bar and a Cancel button.
- Warnings are reported for ragged rows, duplicate or blank headers, and unterminated quotes.

### Data explorer
- A virtual grid: only the visible cells are rendered, which keeps it smooth at 500,000 rows.
- Columns:
  - Sort by one or more columns (Shift+click a header to add one).
  - Resize, reorder by dragging, hide or show, and pin to the left.
- Cells:
  - Select cells, rows or ranges with the mouse or keyboard.
  - Copy as TSV, which pastes straight into a spreadsheet.
- Global search, plus typed filters combined with AND or OR:
  - Text: contains, does not contain, equals, does not equal, starts with, ends with.
  - Numbers: `=`, `≠`, `<`, `≤`, `>`, `≥`, between.
  - Dates: on, before, after, between.
  - Any type: is empty, is not empty.
  - Booleans: is true, is false.
- Live row counts (filtered / total), paging for very large views, and a fullscreen mode.
- **Record view** (toggle in the explorer bar, or press Enter / double-click a row):
  - Shows each row as a card of field / value pairs in a panel beside the grid. Scroll up and down
    through the cards, or use ↑ ↓, Page Up/Down and Home/End.
  - Selecting a row in the grid jumps to its card. Moving through the cards outlines the row in
    the grid, and turns the page if the grid is paged.
  - Each card can select its row. The current record can be copied as field / value lines.
  - Cards follow the current filters, search, sort and visible columns. On narrow screens the panel
    sits below the grid.

### Analysis
- **Overview:** total and filtered rows, columns, duplicate rows, missing values, numeric and text
  column counts, and an estimated size.
- **Column profile:**
  - Count, distinct and missing values.
  - For numbers: min, max, mean, median, standard deviation, percentiles and a histogram.
  - For text: top values and length statistics.
  - For dates: the date range.
  - Each profile can cover all rows or only the filtered ones.
- **Group by:** one or more key columns, with several aggregations (count, count distinct, sum,
  average, min, max). The result can be exported.
- **Pivot table:** row and column fields, a value and an aggregation, with row, column and grand
  totals. Export as CSV, TSV, JSON or XLSX.

### Charts
- Chart types:
  - Bar, horizontal bar and line.
  - Pie and donut.
  - Scatter and histogram.
- Suggested charts based on the column types.
- Date bucketing by day, month, quarter or year.
- Pie charts keep the top 7 slices and fold the rest into "Other". Scatter plots are sampled
  to 5,000 points.
- Charts follow the current filters.
- The palette is colour-blind-safe in both light and dark mode.
- Every chart has a data-table view and PNG export.

### SQL workspace
- SQLite compiled to WebAssembly. It runs in its own worker and is only downloaded the first
  time you open the SQL tab.
- Your data is the table `dataset`. Columns keep their names, so quote any name that contains
  spaces, for example `"Unit Price"`.
- The editor:
  - Syntax highlighting.
  - Autocomplete for keywords, the table and its columns.
  - Run with `Ctrl+Enter`.
- Example queries, a query history for the session, and a Cancel button.
- Errors come with plain-language hints, for example about quoting column names.
- Results are exported the same way as the grid.
- Queries that change the table (`UPDATE`, `DELETE`, `CREATE` and so on) only affect the SQL
  copy of the data. That copy is rebuilt from the current dataset before the next query.

### Transformations
Transformations are non-destructive steps, applied in order to the original import, with undo,
redo, reset and a preview of the first 100 rows. The available steps are:
- Remove duplicate rows or empty rows; remove or rename columns.
- Trim whitespace, change case, and find and replace (match case or whole cell).
- Change a column's type, replace missing values.
- Split a column or combine several into one.
- **Calculated columns.** Formulas use a safe expression language that is parsed and
  interpreted, never evaluated as JavaScript:
  - Operators: arithmetic `+ - * / % ^`, comparison and `&` for joining text.
  - Logic and maths functions: `IF`, `AND`, `OR`, `NOT`, `ROUND`, `FLOOR`, `CEIL`, `ABS`, `SQRT`,
    `LN`, `LOG10`, `POWER`, `MOD`, `MIN`, `MAX`, `COALESCE`, `ISNULL`.
  - Text functions: `LEN`, `UPPER`, `LOWER`, `TRIM`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `CONTAINS`,
    `STARTSWITH`, `ENDSWITH`, `CONCAT`, `TEXT`, `NUMBER`.
  - Date functions: `YEAR`, `MONTH`, `DAY`, `WEEKDAY`, `DATE`, `DATEDIFF`.
  - Column references are written `[Column name]`.

### Export
- Formats: CSV, TSV, JSON, Excel (`.xlsx`), or a copy to the clipboard.
- Scope: all rows, the filtered rows, or the selected rows; visible columns only or all columns.
- **Spreadsheet-safe mode** is on by default. It prefixes values that start with `=`, `+`, `-`,
  `@`, tab or carriage return with `'`, so a spreadsheet cannot run them as formulas.
  Numbers are left alone.

### Interface
- Light, dark or system theme.
- Responsive layout down to phone width.
- Accessibility:
  - Full keyboard support; press `?` for the shortcut list.
  - ARIA roles for the grid, tabs, dialogs and listboxes.
  - Visible focus.
- Empty, loading and error states throughout.

## Privacy and security

- **No network use for your data.** A Content-Security-Policy (`connect-src 'self'`) stops the
  page from contacting any other host. The only requests are for the app's own files: the
  scripts, and the SQLite WebAssembly file when you open the SQL tab.
- **Nothing is persisted.** Data lives in memory and is gone when you close the tab. Only
  preferences (theme, rows per page, spreadsheet-safe export) go in `localStorage`.
- **Untrusted input.** Cell values are only ever rendered as text, never as HTML. An e2e test
  imports `<img src=x onerror=…>` and `<script>` values to check that they stay inert.
- **No `eval`.** Calculated columns use a hand-written parser and interpreter with a length limit,
  a depth limit and a fixed list of functions. SQL runs inside SQLite in a worker, against an
  in-memory database that holds only your table.
- **Formula injection.** Exports are spreadsheet-safe by default (see above). Copying from the
  grid follows the same setting.

## Development

Requirements: Node 22+ and npm.

```bash
npm ci                # install dependencies
npm run dev           # dev server with hot reload: http://localhost:5173
npm test              # unit tests (Vitest)
npm run typecheck     # TypeScript
npm run build         # type-check and build into ../SotoLabs/wwwroot/apps/csv-explorer
npm run test:e2e      # Playwright end-to-end tests (needs a build; starts vite preview itself)
npm run bench         # engine benchmark in Node (100 to 500,000 rows)
npm run bench:browser # benchmark in headless Chromium (needs a build)
node scripts/screenshots.cjs   # regenerate docs/screenshots (needs a build)
```

The build output goes into the Blazor app's `wwwroot/apps/csv-explorer` folder, which is
gitignored. The GitHub Pages workflow runs `npm ci`, `npm test` and `npm run build` before
publishing the .NET app, so the deployed site always includes a fresh build. Running
`dotnet run --project ../SotoLabs` after `npm run build` serves both together locally.

### Project layout

```
src/
  core/      pure engines: parsing, type inference, filters, sorting, stats, group by, pivot,
             expressions, transformations, export, chart data (no DOM, fully unit-tested)
  sql/       SQLite engine wrapper, worker and client
  workers/   parse worker and text decoding
  state/     store and actions
  ui/        Preact components, dialogs and views (charts and SQL are lazy-loaded)
  samples/   built-in sample datasets
tests/unit   Vitest tests for the engines
tests/e2e    Playwright tests for the real app
scripts/     benchmarks and the screenshot script
docs/        architecture, benchmarks, progress log and screenshots
```

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the design and how the libraries were
chosen, [docs/BENCHMARKS.md](docs/BENCHMARKS.md) for performance figures, and
[docs/PROGRESS.md](docs/PROGRESS.md) for the milestone log.

### Dependencies

| Package | Why | Loaded |
| --- | --- | --- |
| `preact` | Small (≈4 kB) React-compatible UI library | always |
| `papaparse` | Robust, streaming CSV parser (quotes, newlines in fields, worker support) | always |
| `chart.js` | Canvas charts that stay fast with many points | on the Charts tab |
| `@codemirror/*`, `@lezer/highlight` | SQL editor with highlighting and autocomplete | on the SQL tab |
| `@sqlite.org/sqlite-wasm` | Official SQLite build for the browser | on the SQL tab, in a worker |

The XLSX writer is a small built-in Office Open XML writer, so no spreadsheet library is needed.
Dev dependencies: Vite, TypeScript, Vitest, Playwright. `npm audit` reports 0 vulnerabilities.

## Testing

- **Unit tests:** 154 tests (Vitest) covering:
  - Parsing, delimiter and type inference, dates and encodings.
  - Filters, sorting, statistics, group by and pivot.
  - The expression language, including rejecting unsafe input.
  - Transformations, export and formula-injection protection.
  - Chart data and the SQL engine (using SQLite's Node build).
  - Regression tests for every issue the code review found.
- **End-to-end tests:** 24 tests (Playwright, Chromium) that drive the built app:
  - Every import path.
  - The grid: search, filters, sort, copy.
  - Record view: selecting, keyboard and button navigation, scrolling, filtering.
  - Export content.
  - Group by and pivot.
  - Charts and PNG export.
  - SQL queries, errors and history.
  - Calculated columns with undo and redo, and rejecting unsafe formulas.
  - Find and replace, shortcuts, themes, and an XSS check.

## Screenshots

| | |
| --- | --- |
| ![Start](docs/screenshots/01-start.png) | ![Explorer](docs/screenshots/02-data-explorer.png) |
| ![Profile](docs/screenshots/03-column-profile.png) | ![Pivot](docs/screenshots/04-pivot.png) |
| ![Charts](docs/screenshots/05-charts.png) | ![SQL](docs/screenshots/06-sql.png) |
| ![Transformations](docs/screenshots/07-transformations.png) | ![Dark mode](docs/screenshots/08-dark-mode.png) |
| ![Record view](docs/screenshots/09-record-view.png) | |

## Known limitations

- **Memory bounds the data size.** Everything is held in memory. About 500,000 rows × 9 columns
  (≈50 MB CSV) is comfortable; a few million rows depends on the device. The grid pages views
  larger than 500,000 rows in 100,000-row pages.
- **Excel files are export-only.** There is no `.xlsx` import (save as CSV first). XLSX export
  writes a single, unstyled sheet.
- **The first SQL query is slow on large data.** At 500,000 rows it takes about 5 s while the data
  is copied into SQLite. Later queries reuse that copy until the data changes.
- **Some steps take over a second at 500,000 rows.** Profiling every column takes about 1.7 s.
  It runs on the main thread, with a loading indicator.
- **Pivots stop at 2,000 rows on screen.** Export always includes every row.
- **Dates are only roughly time-zone aware.** Dates are handled as calendar dates in UTC. Times of
  day are kept but not shown in charts or bucketing.
- **No saved sessions.** This is a deliberate privacy default: closing the tab discards the data.

## Future enhancements

- `.xlsx` / Parquet / JSON import (Parquet via a lazily loaded WebAssembly reader).
- Opt-in session saving to IndexedDB, encrypted with a key the user chooses.
- Move profiling and group-by into a worker so the main thread never blocks.
- Join a second dataset (two tables in the SQL workspace).
- Save and share chart and pivot configurations (configuration only, never data).
- More chart types (stacked bars, box plots, heatmaps) and small multiples.
