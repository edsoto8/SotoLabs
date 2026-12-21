# File Explorer — Performance

All numbers on this page were **measured** on 2026-12-16; nothing here is an estimate. They come from
a Release build (`dotnet publish -c Release`, .NET 10 WebAssembly without AOT) running in headless
Chromium (Playwright 1.63) on a Linux cloud container with 4 vCPUs (Intel Xeon @ 2.30 GHz) and 15 GB
RAM. A typical desktop is likely faster; treat these as relative figures.

Two harnesses:

1. **Engine benchmarks** — `/explorer/benchmark`, a page that runs the search, index, Quick Open and
   sort code inside WebAssembly on synthetic entries generated in memory (fixed seed; no files are
   read). Median of 5 runs (3 for 50,000+ entries). Run with
   `node tests/e2e/bench/explorer-engine-bench.cjs` after publishing.
2. **UI benchmarks** — `tests/e2e/bench/explorer-ui-bench.js` drives the real `/explorer` page with
   the keyboard. Folders come from the test-only picker mock, which serves an **Origin Private File
   System** directory (not the OS file system — real disks, especially network or spinning ones, can be
   slower). Times are wall-clock from the key press until the DOM shows the result, so they include
   Playwright's round trip (a few ms per key).

## Engine (WebAssembly, in-memory entries)

| Operation | 10,000 entries | 50,000 | 100,000 |
| --- | ---: | ---: | ---: |
| Index build from walk batches (pack + store; excludes file I/O) | 18 ms | 75 ms | 160 ms |
| Index pack / packed size | 3 ms / 1.07 MB | 22 ms / 6.3 MB | 50 ms / 13.1 MB |
| Index unpack (load from storage into memory) | 14 ms | 61 ms | 154 ms |
| Filter `ext:cs settlement` | 5.3 ms | 27 ms | 57 ms |
| Filter `size:>10MB` | 1.1 ms | 5.6 ms | 11 ms |
| Filter `modified:last7days type:code` | 1.4 ms | 7.1 ms | 14 ms |
| Quick Open, first query (5 queries) | 18–23 ms | 90–110 ms | 186–223 ms |
| Quick Open, per keystroke while typing | 14 ms | 88 ms | 189 ms |
| Sort by name (natural, folders first) | 18.5 ms | 124 ms | — |
| Sort by size | 12.8 ms | 80 ms | — |
| Command palette fuzzy match (156 commands) | 0.11 ms per query | | |

## UI (headless Chromium, OPFS-backed folders)

| Scenario | Median | Runs |
| --- | ---: | ---: |
| Cold load of `/explorer` to interactive (app files cached by the local server) | 0.64–1.2 s | 3 |
| Add a folder of 10,000 files and finish auto-indexing it | 1.03 s | 1 |
| Open a folder of 10,000 files → first rows visible | 508 ms | 1 |
| … → sizes and dates of all 10,000 loaded | 1.40 s | 1 |
| Go back to the parent folder (cached listing) | 22 ms | 3 |
| Re-open the 10,000-file folder (cached, revalidated in background) | 178 ms | 3 |
| `End` / `Home` in the 10,000-row list | 70 / 89 ms | 5 |
| Hold `↓`: time per key press (100 presses) | 30 ms | 3 |
| Re-sort 10,000 rows by name (click header, selection follows) | 106 ms | 4 |
| Filter 10,000 rows as you type (6 characters, 37 fuzzy matches) | 667 ms total (~110 ms per character) | 3 |
| Add a 30,000-file tree (60 folders) and finish auto-indexing | 4.4 s | 1 |
| Quick Open over 40,000 indexed entries, typing an 11-character name until the match is first | 1.0 s total (~90 ms per character) | 3 |
| Search all locations `ext:cs 0299` using the indexes | 150 ms | 3 |

During the whole UI run the picker mock recorded **zero** write attempts.

## What keeps it fast

- Directory entries cross from JavaScript to .NET packed (names joined by `\0`, numbers as one
  `Float64Array`), not as one object per entry.
- Names and kinds are shown first; sizes and dates are read in chunks of 400 in the background.
- The list is virtualized, and components re-render only when their render key changes.
- Listings are cached (64 folders, LRU) and revalidated in the background after 3 seconds.
- Walks for search, indexing and analysis are breadth-first with bounded concurrency (6 by default)
  and back-pressure, and are cancellable at any time.
- Quick Open narrows incrementally: after the first three characters each keystroke only re-ranks
  the previous matches.
- Previews are debounced while the selection moves; content search reads files in batches and stops at
  the configured limits.

## Known performance limits

- Quick Open's per-keystroke cost grows linearly with indexed entries: about 0.19 ms per 100
  entries on this machine, so ~190 ms per keystroke at 100,000 entries. Typing still works, but
  results lag noticeably above ~200,000 entries. A trigram pre-filter is on the
  [roadmap](roadmap.md).
- Filtering a 10,000-entry folder as you type measured ~110 ms per character end to end (input event,
  filter, re-render). It stays usable, but it is the slowest per-key interaction measured and the
  first candidate for optimisation (see the [roadmap](roadmap.md)).
- Folders with more than ~50,000 direct children were not measured in the UI.
- Content search speed is bounded by how fast the browser reads files; it was not benchmarked here
  beyond functional tests.
