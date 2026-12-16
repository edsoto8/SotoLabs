# Browser compatibility

Notepad needs a browser that runs Blazor WebAssembly (.NET 10), which means any current evergreen
browser. Features that depend on newer APIs are detected at run time. When an API is missing, the
feature falls back as described below; it never fails silently.

**How this was verified.** The Chromium column was exercised by the automated browser tests
(Playwright 1.63, headless Chromium, with a mocked file system). Two exceptions: reconnecting restored
tabs to their files, and the browser's own permission prompts. The Firefox and Safari columns come from
which APIs each browser provides and from the fallback paths. Those fallback paths are the ones the
"without the File System Access API" browser tests run in Chromium. The Firefox and Safari columns
have not been run on those browsers.

| Capability | Chrome / Edge (desktop) | Firefox | Safari (macOS / iOS) | Chrome (Android) |
| --- | --- | --- | --- | --- |
| Edit, undo, find/replace, zoom, tabs, themes | ✅ | ✅ | ✅ | ✅ |
| Open files | File picker (File System Access API) | `<input type=file>` | `<input type=file>` | `<input type=file>` |
| Save in place (Ctrl+S writes the same file) | ✅ | ◐ Save downloads a copy | ◐ Save downloads a copy | ◐ Save downloads a copy |
| Save As with a "save" dialog | ✅ `showSaveFilePicker` | ◐ download | ◐ download | ◐ download |
| Drag and drop to open | ✅ Can then save in place | ✅ Opens. Saving downloads | ✅ Opens. Saving downloads | — |
| Detect changes made by other programs | ✅ | — (no file handle) | — | — |
| Recent files reopen without a picker | ✅ Handles stored in IndexedDB | ◐ Names only | ◐ Names only | ◐ Names only |
| Session recovery (IndexedDB) | ✅ | ✅ | ✅ (Private Browsing may refuse storage) | ✅ |
| One session per browser tab (Web Locks) | ✅ | ✅ 96+ | ✅ 15.4+ | ✅ |
| Restored tabs reconnect to their files | ✅ Asks for write permission on Save | — | — | — |
| Paste from the menu or context menu | ✅ Asks for clipboard permission once | ✅ Shows a paste button | ✅ Shows a paste button | ✅ |
| Ctrl+V / Ctrl+C / Ctrl+X | ✅ | ✅ | ✅ (⌘) | ✅ |
| Print | ✅ | ✅ | ✅ | ✅ |
| New window | ✅ Popup | ✅ Popup | ✅ New tab | ✅ New tab |
| Ctrl+Tab between tabs | ◐ The browser keeps Ctrl+Tab; use Alt+PageDown/PageUp | ◐ Same | ◐ Same | — |
| Spellcheck | ✅ | ✅ | ✅ | ✅ (keyboard) |
| Autocorrect | — (no browser support) | — | ✅ | ✅ (keyboard) |

✅ works · ◐ works with a fallback · — not available

## Fallbacks in detail

- **No File System Access API** (Firefox, Safari, mobile):
  - **Opening:** Open uses a hidden file input.
  - **Saving:** Save and Save As download the file with the current name, encoding and line endings.
    The File menu labels the command "Save (download)", and an info bar says the file went to the
    Downloads folder.
  - **Saved state:** after a download, the tab is marked saved. "Download a copy" never changes the
    saved state.
- **Permission denied while saving:** the error is shown and Save As is offered. Text is never discarded.
- **Storage unavailable** (blocked cookies, some private modes, or quota): an info bar says session
  recovery is unavailable, and closing the tab with unsaved text asks first. Everything else works.
- **Popup blocked** (New window, or "Open files in: New window"): the files open in tabs in the
  current window instead.
- **No Web Locks:** sessions still work. Two tabs of the same browser could then share the "main"
  session, and the most recent save wins.

## Keyboard shortcuts on macOS

The modifier is ⌘ instead of Ctrl, and menus show ⌘-style labels. Alt-only shortcuts (Alt+PageDown and
Alt+PageUp) are not intercepted on macOS, because Option types characters there.
