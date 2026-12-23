---
title: "Building the CSV Explorer: a data tool that never uploads your data"
slug: "building-the-csv-explorer"
date: "2026-12-22"
summary: "How the SotoLabs CSV Explorer filters, charts and runs SQL on half a million rows entirely in the browser, and the design choices that made it work."
tags: ["SotoLabs", "TypeScript", "Performance", "Privacy"]
draft: false
---

The [CSV Explorer](/csv-explorer) is a tool on this site for looking at tabular data. You paste
or open a CSV file, and you can search it, filter it, profile its columns, build pivot tables and
charts, run SQL against it, clean it up and export the result.

It has one rule that shaped almost every decision: **your data never leaves the browser tab.**
There is no server, no upload, no analytics, and nothing is saved when you close the tab. That
rule is great for privacy, but it means the browser has to do all the heavy lifting. This post
walks through how that works.

![The CSV Explorer data grid, showing 426 of 1,000 sales rows filtered by Amount greater than 500 and sorted by Quantity](data-explorer.png)

## Why it isn't written in Blazor

The rest of SotoLabs is a Blazor WebAssembly app, so Blazor was the obvious first choice. It
wasn't the right one here.

The .NET runtime is already about 10 MB to download. Data-heavy work in C# would either run
inside that runtime, which is slower to start, or call into JavaScript for every grid, chart and
worker, and those calls add up when you're moving hundreds of thousands of values. A small
TypeScript app gets direct access to Web Workers, typed arrays and mature browser libraries for
a fraction of the size.

So the explorer is a separate front end built with Vite, Preact and TypeScript. Its build goes
into the Blazor app's `wwwroot/apps/csv-explorer` folder with relative URLs, so it works under
any base path, and the `/csv-explorer` page shows it in an iframe. The iframe also keeps the two
apps' styles and keyboard shortcuts from interfering with each other.

The first screen loads about 60 kB gzipped. The heavy parts load only when you need them: the
chart library when you open Visualizations, the SQL editor when you open the SQL tab, and the
SQLite engine itself on the first query.

## Store columns, not rows

The most important decision was how to hold the data in memory. The obvious shape, an array of
row objects, gets expensive fast: 500,000 rows means 500,000 objects with a property for every
column.

Instead, each column stores its own data:

```ts
interface Column {
  id: string;               // stable across renames ("c0", "c1", …)
  name: string;
  type: 'text' | 'number' | 'date' | 'boolean';
  raw: string[];            // original text, for display and export
  nulls: Uint8Array;        // 1 = empty / null
  num: Float64Array | null; // number, date (epoch ms) or 1/0; NaN = invalid
}
```

Three things fall out of this:

- **Typed arrays are cheap to move.** Parsing happens in a Web Worker, and the worker hands its
  typed arrays to the page by transferring them instead of copying them.
- **Numbers are parsed once.** Filters, sorts and totals read `num` directly instead of
  re-reading text.
- **A view is just a list of row numbers.** Filtering and sorting produce a `Uint32Array` of row
  indexes. The data itself is never copied or reordered.

![Diagram: data goes from paste or file, to a parse worker, to a columnar dataset, to filter and sort. The grid and charts read the filtered rows; the SQL worker reads the dataset](pipeline.svg)

## Keep the main thread free

A browser tab has one main thread for drawing the page and responding to clicks. Anything slow
on it makes the whole app feel frozen, so the explorer keeps heavy work elsewhere.

**Parsing runs in a worker.** The worker:

- decodes the bytes (UTF-8, UTF-16 or Windows-1252);
- splits them into fields using PapaParse, which handles quotes and line breaks inside fields;
- works out the delimiter, the header row and each column's type.

It reports progress to a loading bar, and Cancel simply terminates it.

**Type detection is careful.** A column only becomes a number, date or boolean when at least
98% of a sample of its values match. Codes with leading zeros, like `00123`, and very long
integers stay text, so nothing gets silently mangled. For dates, it works out from the values
themselves whether they're written day-first or month-first.

**The grid draws only what you can see.** It's a custom component, and only the visible rows
and columns exist on the page at any moment. That keeps scrolling smooth at 500,000 rows.
Browsers also limit how tall a scrolling area can be, so views larger than that are split into
pages.

**Slow work is split up.** Measurements showed that counting duplicate rows blocked the page for
about 0.8 seconds at 500,000 rows. It now runs in small chunks between frames, so the grid
responds immediately and the count appears a moment later.

## SQL in the browser

The SQL tab runs real SQLite, compiled to WebAssembly, in its own worker. Your data appears as a
table called `dataset`.

![The SQL workspace running a GROUP BY query over the sales sample, with the schema listed on the left and ten result rows](sql.png)

DuckDB-Wasm was the other candidate, and it's excellent for analytics. But it is much larger, and
its fastest mode needs special cross-origin isolation headers that GitHub Pages can't send. The
official SQLite build is about 420 kB compressed and needs nothing special.

The hard part was getting the data into SQLite quickly. At 500,000 rows:

| Approach | Load time |
|---|---:|
| One `INSERT` per row | 12.3 s |
| Multi-row `INSERT` statements | 9.0 s |
| Batches of 5,000 rows sent as JSON and expanded inside SQLite with `json_each()` | 6.3 s |

Values are always passed as parameters, never pasted into the SQL text. And if a query changes
the table with `UPDATE` or `DELETE`, the SQL copy is rebuilt from your data before the next
query, so experiments in SQL can't quietly change what the rest of the app shows.

## Treat every file as hostile

A CSV file can contain anything, so the explorer assumes it might be malicious:

- **No network access for data.** The page's Content-Security-Policy (`connect-src 'self'`)
  blocks connections to any other site, as a backstop in case a bug or a library ever tried.
- **Cells are text, never HTML.** Nothing uses `innerHTML`. A browser test imports values like
  `<img src=x onerror=…>` and `<script>` and checks that they stay plain text.
- **Formulas without `eval`.** Calculated columns, like `ROUND([UnitPrice] * Quantity, 2)`, use
  a small expression language with its own parser and interpreter. It knows a fixed list of 37
  functions, limits length and nesting, and treats names like `constructor` or `__proto__` as
  unknown.
- **Spreadsheet-safe export.** A cell such as `=HYPERLINK(…)` can run as a formula when an
  exported file is opened in a spreadsheet. By default, exports put an apostrophe in front of
  values that start with `=`, `+`, `-`, `@`, a tab or a carriage return, unless they're plain
  numbers:

```ts
const FORMULA_START = /^[=+\-@\t\r]/;

export function sanitizeForSpreadsheet(value: string): string {
  if (!FORMULA_START.test(value)) return value;
  if (!Number.isNaN(parseNumber(value))) return value; // keep -5 as -5
  return `'${value}`;
}
```

## How fast is it?

The project has two benchmarks. One times the engines in Node; the other drives the real app in
headless Chromium and times what a user waits for. These are the browser numbers, measured in a
4-core cloud container:

| Rows | File size | Import to grid | Search | Sort | First SQL query |
|---:|---:|---:|---:|---:|---:|
| 10,000 | 0.8 MB | 0.19 s | 0.03 s | 0.04 s | 0.3 s |
| 100,000 | 7.7 MB | 0.7 s | 0.11 s | 0.09 s | 1.4 s |
| 500,000 | 38.6 MB | 3.0 s | 0.32 s | 0.28 s | 4.7 s |

The first SQL query is the slow one because it includes downloading SQLite and loading the data
into it. Later queries reuse that copy: a `GROUP BY` over all 500,000 rows takes under a second.

## What the tests caught

The data engines are pure functions with no dependence on the page, which makes them easy to
test. There are 154 unit tests and 24 browser tests, and an independent code review found about
a dozen real bugs. Each one now has a regression test. A few favourites:

- **Splitting a column crashed on large files.** `Math.max(...parts)` passes every element as a
  separate argument, which overflows the stack on a big enough array. A plain loop fixed it.
- **The import preview cut a character in half.** Taking the first few kilobytes of a file could
  split a multi-byte UTF-8 character, and the broken byte made detection guess Windows-1252.
- **Group-by keys collided.** The text `#5` and the number 5 could end up in the same group.
- **SQL changes leaked.** An `UPDATE` in one query carried over into the next, which is what led
  to rebuilding the SQL copy.

## Limits, and what's next

It has clear limits. Everything lives in memory, so about 500,000 rows of a dozen
columns is comfortable, and a few million depends on the device. Excel files can be exported but
not imported. Profiling every column of a very large file still runs on the main thread, and
takes about 1.7 seconds at 500,000 rows.

Next on the list:

1. Import for `.xlsx`, JSON and Parquet files.
2. Moving profiling and group-by into a worker, so the page never blocks.
3. Joining a second file in the SQL workspace.
4. Optional, encrypted session saving, off by default.

## What I'd take to the next project

- **Pick the data layout first.** Columns and typed arrays made nearly everything else easier:
  moving data out of workers, fast filters and sorts, and flat memory use.
- **Measure, then fix.** Every performance fix here came from a benchmark, not a guess.
- **Use the right tool inside the stack you have.** The site is Blazor, and this one page is
  TypeScript, and that's fine. An iframe and a build step were all it took to fit them together.

Give it a try with your own file, or one of the built-in samples: [open the CSV Explorer](/csv-explorer).
