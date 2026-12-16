# Feature parity with Windows 11 Notepad

✅ done · ◐ done differently because of the browser · ✖ not done (see [known limitations](known-limitations.md))

Every ✅ row is covered by an automated test: unit/component tests (`tests/SotoLabs.Tests`), browser
tests (`tests/e2e`), or both.

## Window and layout

| Feature | Status | Notes |
| --- | --- | --- |
| Title row with app and document name | ✅ | The browser tab title is `*name - Notepad` when the document is modified |
| Horizontal document tabs with a + button | ✅ | |
| File / Edit / View menu bar and a settings (⚙) button | ✅ | Full keyboard access: F10, arrows, type-ahead, Esc |
| Full-size editor | ✅ | |
| Status bar: Ln/Col, characters, zoom, line ending, encoding | ✅ | Selection shows "n of m characters". Line ending and encoding are menus |
| Light, dark and system theme | ✅ | |
| Responsive layout | ✅ | Tested at 390 × 844 |
| Accessibility | ✅ | ARIA menubar/menu/tablist/dialog roles, focus trap in dialogs, axe-core: 0 violations |

## File menu

| Feature | Status | Notes |
| --- | --- | --- |
| New tab (Ctrl+N) | ◐ | The + button and the File menu always work. Browsers keep Ctrl+N for themselves in a normal tab |
| New window (Ctrl+Shift+N) | ◐ | Opens a browser popup window with its own session. Ctrl+Shift+N is reserved by browsers in a normal tab |
| Open (Ctrl+O) | ✅ | Multiple files. Any extension is treated as text |
| Save (Ctrl+S) | ✅ | Writes in place with the File System Access API, otherwise downloads (labelled "Save (download)") |
| Save as (Ctrl+Shift+S) | ✅ | |
| Save all (Ctrl+Alt+S) | ✅ | |
| Print (Ctrl+P) | ✅ | Prints plain text with the current font |
| Close tab (Ctrl+W) / Close all tabs | ✅ | Asks to save, don't save or cancel for each modified tab. In Chrome, Ctrl+W closes the browser tab instead; use the tab's × or the File menu |
| Recent files | ◐ | Reopening works without a picker only where file handles can be stored (Chromium) |
| Drag and drop to open | ✅ | |
| Overwrite warning | ✅ | When the file changed since it was opened |
| Detect changes by other programs | ✅ | On window focus and before saving. Offers Reload |
| Download a copy | ✅ | Never changes the saved state |

## Edit menu

| Feature | Status | Notes |
| --- | --- | --- |
| Undo / Redo (Ctrl+Z / Ctrl+Y, Ctrl+Shift+Z) | ✅ | Per document, multi-level, typing grouped like Windows. Menu items are disabled when there is nothing to undo |
| Cut / Copy / Paste / Delete | ✅ | Paste inserts plain text only |
| Find (Ctrl+F), Find next (F3), Find previous (Shift+F3) | ✅ | |
| Replace (Ctrl+H) | ✅ | |
| Go to line (Ctrl+G) | ✅ | |
| Select all (Ctrl+A) | ✅ | |
| Time/Date (F5) | ✅ | Local format, e.g. `3:45 PM 12/16/2026` for en-US |
| Context menu | ✅ | The browser's native menu is used on touch screens |
| IME composition | ✅ | A composition is one undo step and is never interrupted by the app |
| Spellcheck / autocorrect toggles | ✅ | Autocorrect is a hint (`autocorrect`, `autocapitalize`) that only some browsers honour |

## Find and replace

| Feature | Status | Notes |
| --- | --- | --- |
| Match case | ✅ | |
| Wrap around | ✅ | Shows "wrapped" when the search wraps |
| Match count ("2 of 5") | ✅ | |
| Replace one / Replace all with the count | ✅ | Replace all is one undo step |
| Literal search (no regular expressions) | ✅ | `.*` finds a dot and a star |
| Highlight while the find box has focus | ✅ | Drawn by a mirror overlay |

## Go to line

| Feature | Status | Notes |
| --- | --- | --- |
| Shows the current line and the number of lines | ✅ | |
| Validates the input | ✅ | Must be 1…number of lines |
| Counts logical lines with word wrap on | ✅ | |

## View

| Feature | Status | Notes |
| --- | --- | --- |
| Zoom in / out / reset, 25–500 %, saved | ✅ | Ctrl+=, Ctrl+−, Ctrl+0 and Ctrl+mouse wheel, in steps of 10 % |
| Word wrap | ✅ | Saved |
| Status bar on/off | ✅ | Saved |

## Tabs

| Feature | Status | Notes |
| --- | --- | --- |
| Separate state per tab | ✅ | Text, caret, scroll, undo, encoding, line ending |
| Reorder | ✅ | Drag, context menu, Ctrl+Shift+←/→ on a focused tab |
| Rename untitled tabs | ✅ | Double-click or F2. Invalid file name characters are rejected |
| Temporary name from the text | ✅ | Until it is saved, an untitled tab is named after the first words of its first non-blank line (up to 40 characters). Markdown-style marks (`#`, `-`, `>`, `1.`, `*`, `_`, backticks) and characters not allowed in file names are left out. Save As suggests that name plus `.txt`. Renaming a tab keeps the chosen name |
| Close other tabs / close all | ✅ | |
| Reopen closed tab (Ctrl+Shift+T) | ✅ | Last 10 tabs. From the File menu or the tab context menu where the browser keeps Ctrl+Shift+T |
| Modified indicator | ✅ | A dot, and "unsaved changes" in the tab's accessible name |
| Next / previous tab | ✅ | Alt+PageDown / Alt+PageUp and the View menu. Ctrl+Tab only where the browser passes it on |
| Middle-click closes a tab | ✅ | |

## Encodings and line endings

| Feature | Status | Notes |
| --- | --- | --- |
| UTF-8, UTF-8 with BOM, UTF-16 LE/BE, ANSI (Windows-1252) | ✅ | BOM-less UTF-16 is detected and preserved |
| BOM detection, UTF-8 by default | ✅ | Invalid UTF-8 opens as ANSI, with every byte preserved |
| Change the encoding / reopen with an encoding | ✅ | From the status bar |
| Warn about characters the encoding can't store | ✅ | Offers Save as UTF-8, Save anyway or Cancel |
| Byte-exact round trip of unchanged files | ✅ | Tested for every encoding and line ending |
| Detect, preserve and convert CRLF / LF / CR | ✅ | |
| Mixed line endings: no silent changes | ✅ | Preserved until edited, then asks before converting |

## Session recovery and settings

| Feature | Status | Notes |
| --- | --- | --- |
| Restore tabs, unsaved text, order, active tab, encodings, caret and scroll | ✅ | |
| Recently closed tabs survive a refresh | ✅ | |
| Debounced storage; can be turned off or cleared | ✅ | |
| Never presented as saving | ✅ | Restored files keep their unsaved dot until you save |
| Theme, font family / style / size with a preview | ✅ | |
| Word wrap, spellcheck, autocorrect, status bar, tab width | ✅ | |
| Defaults for new files: encoding and line ending | ✅ | |
| Startup: restore the session or start with a new tab | ✅ | |
| Open files in a new tab or a new window | ✅ | |
| Clear recent files, clear session data, reset preferences | ✅ | |

## Not included (by design)

AI features, Markdown or other formatting, rich text, syntax highlighting, accounts, cloud sync and
plugins are outside the scope of this project.
