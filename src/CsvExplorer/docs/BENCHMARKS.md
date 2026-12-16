# Benchmarks

Two benchmarks cover 100, 1,000, 10,000, 100,000 and 500,000 rows of generated sales data
(dates, text, numbers, booleans and free-text notes). Both use seeded generators, so every run uses
the same data.

- `npm run bench` times the engines in Node (V8 is the engine the browser uses). It uses the
  built-in sales sample scaled up, with 13 columns.
- `npm run bench:browser` uploads a generated 12-column CSV to the production build in headless
  Chromium. It times what a user sees, from the action until the result is on screen. Run it
  after `npm run build`.

Both were run in a cloud container: 4 vCPU (Intel Xeon, 2.3 GHz), 15 GB RAM, Node 22.23.
A typical laptop is similar or faster. Times are in milliseconds, from a single run with a
warm JIT.

## In the browser (what the user waits for)

| rows | file MB | import → grid | search | sort | first SQL query | JS heap MB |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 | 0 | 87 | 22 | 53 | 197 | 10 |
| 1,000 | 0.1 | 93 | 28 | 44 | 190 | 10 |
| 10,000 | 0.8 | 186 | 25 | 38 | 300 | 11 |
| 100,000 | 7.7 | 693 | 111 | 93 | 1,383 | 86 |
| 500,000 | 38.6 | 2,964 | 315 | 283 | 4,670 | 342 |

What each column measures:

- **import → grid:** upload a file, parse it in the worker, infer the types, and show the first rows
  in the grid.
- **search:** type into the search box until the row count updates, minus the 200 ms typing
  debounce.
- **sort:** click a header until the first row of the grid is the sorted one.
- **first SQL query:** the default `SELECT * FROM dataset LIMIT 100`. This includes downloading
  and starting SQLite and copying the dataset into it, which dominates the time. Later queries
  reuse the loaded table. The engine table below shows their cost: a `GROUP BY` over every row
  takes 45 ms at 100,000 rows and 0.85 s at 500,000 rows.

## Engines (Node)

| rows | CSV MB | parse | heap MB | filter | sort | profile all columns | group by | pivot | calculated column | export CSV | SQL load | SQL query |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 100 | 0.0 | 5.6 | 0 | 0.6 | 0.3 | 1.3 | 0.7 | 0.5 | 1.4 | 0.5 | 14 | 1.3 |
| 1,000 | 0.1 | 17 | 0 | 0.7 | 1.0 | 4.9 | 1.0 | 1.5 | 1.3 | 2.2 | 14 | 0.8 |
| 10,000 | 1.0 | 76 | 3 | 7.9 | 7.2 | 42 | 7.6 | 4.9 | 12 | 14 | 113 | 8.0 |
| 100,000 | 10.1 | 417 | 31 | 69 | 59 | 370 | 33 | 45 | 56 | 240 | 994 | 45 |
| 500,000 | 50.7 | 1,551 | 119 | 420 | 319 | 1,651 | 115 | 133 | 254 | 955 | 6,250 | 849 |

The operations measured:

- **filter:** `Region equals north AND Amount > 100`, plus a global search for "office".
- **sort:** two keys, Customer ascending then Amount descending. Text keys use locale-aware
  comparison.
- **profile all columns:** a full profile of every column, including percentiles, top values and
  histograms. The UI only profiles the column you select, so a single column takes about a tenth
  of this.
- **group by:** by Region and Department, with count, sum and average of Amount, and
  distinct customers.
- **pivot:** Region × Department, sum of Amount, with totals.
- **calculated column:** `ROUND([UnitPrice] * Quantity * (1 - Discount), 2)`.
- **SQL load:** copying the dataset into SQLite in 5,000-row JSON batches.
- **SQL query:** `GROUP BY Region` with `COUNT` and `SUM`.

The Node file is larger than the browser file at the same row count (50.7 MB vs 38.6 MB at
500,000 rows), because it has an extra column and longer text. That is the main reason its parse
time is not directly comparable with the browser's import time.

## What changed because of these numbers

| Finding | Change | Effect at 500,000 rows |
| --- | --- | --- |
| Copying data into SQLite row by row took 12.3 s | Multi-row `INSERT` (9.0 s), then JSON batches read with `json_each()` | 6.3 s (engine), 4.7 s first query in the browser |
| Counting duplicate rows blocked the main thread for about 0.8 s after import | Count in 25,000-row chunks between frames, cancelled if the data changes | The grid responds immediately; the count appears shortly after |
| Splitting a column with `Math.max(...parts)` overflowed the stack | Compute the widest split in a loop | Works at any row count (regression test at 200,000 rows) |

## Practical limits

- Up to about 100,000 rows, search and sort respond in about 0.1 s and import takes under 0.7 s.
  The first SQL query takes about 1.4 s.
- At 500,000 rows:
  - Import takes about 3 s.
  - Search, sort and filters take 0.3–0.5 s.
  - Profiling every column takes about 1.7 s.
  - The first SQL query takes about 5 s; later ones under 1 s.
- The JS heap is about 0.7 KB per row for the 12-column browser file (342 MB at 500,000 rows).
  This includes the grid, the indexes and the working copies. A few million rows is possible on a desktop browser with enough memory, but it has not
  been tuned for that.

Two limits were designed in from the start, not found by measuring. The pivot renders the first
2,000 rows and exports all of them. The grid pages views larger than 500,000 rows, because
browsers cap the height of a scrolling element.
