# Development plan

How the Notepad page was built and checked, milestone by milestone. Each milestone ended with
automated tests and a check in a real browser (headless Chromium driven by Playwright) before the
next one started.

## Milestones

| # | Milestone | Deliverables | Verified by |
| --- | --- | --- | --- |
| 1 | Foundations | Models, `EncodingService`, `LineEndingService`, `SearchService`, `DocumentService`, keyboard shortcut table | Unit tests, including byte-level round trips for every encoding |
| 2 | Editor core | `editor.js` with one textarea per tab, status bar, shortcuts, page layout and themes | Browser checks of typing, status bar and themes |
| 3 | File workflows | `files.js` (pickers, fallbacks, drag and drop), open, save and save-as flows, overwrite and external-change checks, unrepresentable-character prompts | Browser tests with a mocked File System Access API, and fallback tests without it |
| 4 | Edit features | Custom undo history, clipboard, find/replace panel, go to line, time/date, context menu | Unit tests for search, and browser tests for editing |
| 5 | Tabs and session | Tab bar (reorder, rename, close others, reopen), IndexedDB session recovery, Web Locks, settings dialog | Browser tests across reloads and navigation |
| 6 | Hardening | Performance pass on 1 KB–50 MB files, size limits, accessibility audit (axe-core), code review fixes | Performance runs, axe-core with 0 violations, regression tests |
| 7 | Release | Documentation, screenshots, test gate in the deploy workflow | Release build served like GitHub Pages, full test suite |

## Notable course corrections

- **Undo moved from the browser to the app (milestone 4).** At first, edits went through
  `execCommand("insertText")` to keep the browser's undo. The performance pass showed multi-second
  stalls in large documents, up to 178 s for a 1 MB paste. The editor now records its own history and
  applies edits with `setRangeText`.
- **Size limits were lowered (milestone 6).** Measurements showed that Chromium's textarea itself
  takes hundreds of milliseconds per keystroke above 10 MB. The limits became: warn above 5 MB,
  refuse above 20 MB.
- **A code review (milestone 6) found and fixed these problems:**
  - A pending session save could wipe recovery data when you left the page.
  - Returning to the page started a new session instead of reusing yours.
  - In-app navigation discarded unsaved text without asking when recovery was off.
  - A blocked popup lost files that were being moved to a new window.
  - Pruning could race with documents being opened.
  - A keystroke typed just before closing could be missed by the unsaved-changes check.
  - Pressing Enter on Replace replaced the wrong match.
  - The status bar could show "Col 0".
  - An undo step could be lost.
  - Two accessibility problems in the tab strip.

  Each fix has a regression test.
- **Last-moment edits (milestone 7).** Browser tests showed that the final keystrokes before a reload
  were sometimes lost, because an IndexedDB write started while the page is closing may not finish.
  Pending text is now also written synchronously to localStorage when the page is hidden.

## Test suites

| Suite | Tool | Count | What it covers |
| --- | --- | --- | --- |
| `tests/SotoLabs.Tests/Services` | xUnit | 564 | Encodings and byte round trips, line endings, search, documents, sessions, settings, shortcuts, text transport |
| `tests/SotoLabs.Tests/Components` | bUnit | 97 | Menus, dialogs, find panel, status bar, tabs |
| `tests/SotoLabs.Tests/Models` | xUnit | 46 | Settings normalization, document snapshots, encoding and line-ending metadata |
| `tests/e2e/editing.test.js` | Playwright | 9 | Typing, undo/redo, clipboard, zoom, find/replace, go to line |
| `tests/e2e/files.test.js` | Playwright | 15 | Byte-exact round trips for every encoding and line ending, conversions, fallbacks, permissions, external changes, large files, print |
| `tests/e2e/tabs-session.test.js` | Playwright | 11 | Tabs, prompts, session recovery, settings, storage failures |
| `tests/e2e/ui.test.js` | Playwright | 8 | Site integration, deep links, keyboard menus, accessibility structure, themes, mobile, XSS safety, new window |

Totals: 707 unit and component tests and 43 browser tests, all passing.
