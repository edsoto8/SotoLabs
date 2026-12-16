# Performance

## How it was measured

- **Environment:** a Release build (`dotnet publish -c Release`) served as static files, headless
  Chromium (Playwright 1.63), a 1200 × 800 window, and the mocked File System Access API from
  `tests/e2e/fs-mock.js`. The test machine is a shared Linux container, so treat the numbers as
  relative rather than absolute.
- **Test files:** ASCII text with CRLF line endings and 85-character lines, and the word `NEEDLE` at
  the end.

| Measurement | How |
| --- | --- |
| Open | Ctrl+O until the status bar shows the character count, including decoding and line-ending detection. Includes the large-file prompt where one is shown |
| Typing | Time from `keydown` to the next frame after the change, at the end of the document. Median and worst of 20 keystrokes |
| Find | Typing `NEEDLE` (last word of the file) in the Find box until "1 of 1" appears, minus the 200 ms typing debounce |
| Replace all | Replace every "dog" (one per line) with "fox", until the replacement count appears. One undo step |
| Save | Ctrl+S until the file is written: encode, convert line endings, write |
| Heap | JavaScript heap after the steps above (Chromium `performance.memory`) |

## Results

| File size | Open | Typing (median / worst) | Find | Replace all | Save | JS heap |
| --- | --- | --- | --- | --- | --- | --- |
| 1 KB | 111 ms | 8 / 25 ms | 46 ms | 49 ms | 19 ms | 6 MB |
| 100 KB | 132 ms | 14 / 22 ms | 80 ms | 63 ms | 32 ms | 7 MB |
| 1 MB | 346 ms | 34 / 42 ms | 131 ms | 295 ms | 72 ms | 20 MB |
| 5 MB | 1.3 s | 133 / 198 ms | 0.5 s | 1.4 s | 0.2 s | 75 MB |
| 10 MB (shows the large-file prompt) | 2.7 s | 273 / 570 ms | 1.1 s | 2.7 s | 0.5 s | 135 MB |
| 25 MB | Refused with a message | — | — | — | — | — |

### Where the typing time goes

Most of the typing latency on large files comes from the browser's own `<textarea>`. A bare textarea
with no app code on the same machine measured 21 ms per keystroke at 1 MB, 112 ms at 5 MB and 232 ms
at 10 MB. Notepad adds about 10–40 ms on top. This comes from the change detection, which compares the
whole text natively, and the per-frame status update. The status bar caches line positions, so caret
moves don't rescan the document.

An earlier build used `document.execCommand("insertText")` so that the browser's undo would work.
Pasting 100 KB into a 1 MB document then took 24 seconds, and pasting 1 MB took 178 seconds. Notepad
now applies edits with `setRangeText` and keeps its own undo history. The same paste takes about 20 ms.

## Size limits

| Size | Behaviour |
| --- | --- |
| Up to 5 MB | Opens normally |
| 5–20 MB | Asks first: "Large files can make typing, searching and saving slower. Open it anyway?" |
| Over 20 MB | Refused with "Notepad can open files up to 20 MB". Nothing is loaded |

Session recovery adapts to size. Documents over 1 M characters are stored 3 s after typing stops
instead of 800 ms. Only documents up to 1 M characters get the extra synchronous copy when the page
closes. Recently closed tabs over 5 M characters are kept only in IndexedDB, not in memory.

## Reproduce

```bash
scripts/e2e.sh                     # builds the Release output in artifacts/e2e-publish
node tests/perf/notepad-perf.js    # prints one JSON line per file size
SIZES=1048576,10485760 node tests/perf/notepad-perf.js   # choose sizes in bytes
```

The browser tests also cover a 6 MB "warn" case and a 21 MB "refuse" case.
