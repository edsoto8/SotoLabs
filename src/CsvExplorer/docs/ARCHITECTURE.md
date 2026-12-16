# CSV Explorer — Architecture

CSV Explorer is a client-only web app. There is no backend, database or external
service: the browser downloads static files from GitHub Pages and does every
computation locally.

## Where it lives

```
src/CsvExplorer/            Vite + Preact + TypeScript front-end (this app)
  src/core/                 Pure engines, no DOM: parse, infer, filter, sort, stats,
                            aggregate, pivot, chart data, expressions, transforms, export
  src/sql/                  SQL engine (SQLite WebAssembly) + worker + client
  src/workers/              CSV parsing worker, text decoding
  src/state/                Observable store and application actions
  src/ui/                   Shell, grid, dialogs and workspace views
  tests/unit/               Vitest unit tests for the engines
  tests/e2e/                Playwright tests against the production build
  scripts/                  Engine and browser benchmarks
src/SotoLabs/Pages/CsvExplorer.razor   Blazor page that embeds the app
src/SotoLabs/wwwroot/apps/csv-explorer Build output (git-ignored, produced by `npm run build`)
```

### Why a separate front-end inside the Blazor site

The SotoLabs site is a Blazor WebAssembly app. Building the explorer in Blazor
would mean either C# engines (slow to start: the .NET runtime is already ~10 MB
and data-heavy work through JS interop is costly) or JS engines behind interop.
A small TypeScript app gives direct access to Web Workers, typed arrays and the
JS ecosystem (SQLite-Wasm, Chart.js, CodeMirror) at a fraction of the size.

The app is built into the Blazor project's `wwwroot/apps/csv-explorer/` with
relative asset URLs (`base: './'`), so `dotnet publish` ships it unchanged and it
works under any base path (`/SotoLabs/` on GitHub Pages). The Blazor page
`/csv-explorer` shows it in an `<iframe>` inside the site layout and links to it
for a full-tab view. The iframe keeps the two apps' styles, globals and
keyboard handling isolated. The deploy workflow runs `npm ci`, `npm test` and
`npm run build` before `dotnet publish`.

## Data model

A dataset is **columnar**, not an array of row objects:

```ts
interface Column {
  id: string;            // stable across renames ("c0", "c1", …)
  name: string;
  type: 'text' | 'number' | 'date' | 'boolean';
  detectedType: DataType;
  raw: string[];         // original text, used for display and export
  nulls: Uint8Array;     // 1 = empty / null
  num: Float64Array | null; // number, epoch ms (UTC) or 1/0; NaN = null or invalid
  invalid: number;       // values that do not parse as `type`
}
```

* 500,000 rows × 13 columns is 6.5 M strings plus typed arrays (~120 MB heap) instead of 500 k objects with 13 properties each.
* Typed arrays are transferable: the parse worker hands them to the main thread without copying.
* Comparisons, filters and aggregates read `num` directly, never re-parsing text.
* Rows are addressed by index; a view (filtered + sorted) is a `Uint32Array` of row indices.

## Engines (src/core)

| Module | Responsibility |
| --- | --- |
| `parser.ts` | Delimiter detection (`,` `\t` `;` `|`, scored by field-count consistency), header detection, PapaParse tokenising, ragged-row repair and warnings, unique column names. |
| `inference.ts` | Null tokens, number formats (currency, thousands separators, accounting negatives, percents), dates (ISO, MDY/DMY detection, month names), booleans; type chosen when ≥ 98 % of a 20 k-value sample matches. Leading-zero codes and 16+-digit integers stay text. |
| `filter.ts` | Typed operators compiled to predicates once per run; AND/OR; global search over visible columns with a cached lower-cased copy. |
| `sort.ts` | Multi-column stable sort. Text is ranked once (Intl.Collator, numeric) so the comparator compares integers; empties always last. |
| `stats.ts` | Dataset overview and column profiles: unique/duplicate/null counts, top values, histograms, sum/mean/median/min/max/std. dev./percentiles (linear interpolation). |
| `aggregate.ts`, `pivot.ts` | Hash group-by with streaming accumulators (count, distinct, sum, avg, min, max); pivot with row/column dimensions, grand totals and a column cap. |
| `chartData.ts` | Chart configuration → series data (category aggregation, date bucketing, pie "Other" folding, scatter sampling, histograms) and chart suggestions. |
| `expression.ts` | The calculated-column language: tokenizer → recursive-descent parser → AST → compiled closures. See *Security*. |
| `transform.ts` | Pure `Dataset → Dataset` steps. Untouched columns are shared, never copied or mutated. |
| `export.ts` | RFC 4180 CSV/TSV, JSON, a minimal XLSX writer (stored ZIP + CRC-32), formula-injection protection. |

Every engine is a pure function of its inputs, which is what makes them easy to
unit-test and to benchmark in Node.

## State and UI

`src/state/store.ts` is a 30-line observable store with a `useSelector` hook
(re-renders only when the selected slice changes). `src/state/app.ts` holds:

* `original` — the imported dataset, never modified;
* `steps` / `stepResults` — the transformation history, with the dataset after each step cached, so undo is instant and redo re-applies one step;
* `dataset` — the current (transformed) dataset every view reads;
* `filters`, `search`, `sort`, `layout`, and the derived `filtered` / `view` row-index arrays.

Filtering and sorting are recomputed in one place (`refreshView`) when their
inputs change; runs that are superseded by newer input are dropped.

The grid (`ui/components/DataGrid.tsx`) is custom: fixed row height, vertical and
horizontal virtualisation (only visible rows × visible columns are in the DOM),
sticky header and pinned columns, range selection, keyboard navigation and
clipboard copy. Cells are rendered as text nodes only.

Heavy views load on demand: Chart.js (~230 kB) when *Visualizations* opens;
CodeMirror + the SQL client (~370 kB) when *SQL Workspace* opens; the SQLite
WebAssembly binary (~900 kB, 420 kB compressed) only when the first query runs.
The initial bundle is ~180 kB (60 kB gzipped).

## Workers

* **Parse worker** — decodes bytes (UTF-8, UTF-16 with BOM, Windows-1252 fallback), parses, infers types and posts the columns back with their typed-array buffers transferred. Progress messages drive the loading indicator; *Cancel* terminates the worker. If workers are unavailable, parsing falls back to the main thread.
* **SQL worker** — owns an in-memory SQLite database. The dataset is loaded on the first query (and again after it changes) in batches of 5,000 rows sent as one JSON parameter and expanded by `json_each()` inside SQLite; values are always bound parameters, never spliced into SQL. *Cancel* terminates the worker; the next query starts a fresh one.

## Security and privacy design

* **No network use for data.** Nothing posts, fetches or beacons data. The page's Content-Security-Policy (`connect-src 'self'`) blocks connections to other origins as defence in depth; the only same-origin fetch is the SQLite `.wasm` file.
* **No persistence of data.** Only UI preferences (theme, side panel, page size, safe-export) are stored in `localStorage`. The SQLite database is in memory (no OPFS). Query history lives in memory for the session.
* **No logging of values.** The app has no analytics or telemetry; errors shown to the user never include cell values beyond what they typed.
* **Untrusted text.** Values are rendered only as text children (Preact escapes them); there is no `innerHTML`/`dangerouslySetInnerHTML` anywhere. The e2e suite imports `<img onerror>` and `<script>` payloads and checks they stay inert.
* **Safe expressions.** Calculated columns use a hand-written parser and evaluator. It recognises only literals, column references, operators and a fixed table of functions (`Map` lookup, so `constructor` or `__proto__` are just unknown names). There is no `eval`, `new Function` or property access on JS objects. Input length and nesting depth are capped.
* **Formula injection.** With *Spreadsheet-safe* on (the default), exported values that start with `=`, `+`, `-`, `@`, tab or CR are prefixed with `'` unless they are plain numbers.
* **XLSX** uses inline strings with XML escaping and strips characters that are invalid in XML.

## Libraries — evaluation and decisions

| Need | Chosen | Alternatives considered | Why |
| --- | --- | --- | --- |
| UI framework | **Preact 11** (~5 kB) | React 19, Svelte, Blazor | Tiny, familiar JSX/hooks API, fast enough because the grid does its own virtualisation. |
| CSV tokenising | **PapaParse** | d3-dsv, csv-parse, hand-written | Battle-tested quoting/multiline handling and malformed-row reporting; works in a worker. Detection and typing are our own. |
| Data grid | **Custom** | AG Grid Community, TanStack Table + Virtual, Glide Data Grid | AG Grid's free edition lacks range selection and adds ~300 kB; TanStack/Glide work on row objects. A columnar, typed-array grid keeps memory flat at 500 k rows. |
| SQL | **SQLite-Wasm** (official build) | DuckDB-Wasm, AlaSQL, sql.js | DuckDB-Wasm is far larger (tens of MB) and its fast paths need cross-origin isolation headers that GitHub Pages cannot send; AlaSQL is slower and less standard. The official SQLite build is ~420 kB compressed, runs in a worker and needs no special headers for an in-memory database. |
| Charts | **Chart.js 4** | ECharts, Plotly, Vega-Lite | Small (~75 kB gzipped), canvas-based (fast for thousands of points), straightforward PNG export. |
| SQL editor | **CodeMirror 6** | Monaco, a plain textarea | Modular (only SQL language + autocomplete loaded), accessible, ~120 kB vs Monaco's multiple MB. |
| XLSX export | **Own minimal writer** | SheetJS | SheetJS's npm package is outdated and the current build is distributed off-npm; a single-sheet writer is ~150 lines. |
| Build/test | **Vite 8, Vitest, Playwright** | Webpack, Jest, Cypress | Fast builds with workers/WASM support; Vitest shares Vite's config; Playwright drives real Chromium. |

`@preact/preset-vite` was dropped after `npm audit` flagged its dependency tree;
JSX is configured directly through Vite's transformer. Preact 11 no longer
appends `px` to numeric inline styles, so `src/ui/styleUnits.ts` restores that
behaviour with a small `options.vnode` hook (as `preact/compat` does) rather than
pulling in all of `compat`.
