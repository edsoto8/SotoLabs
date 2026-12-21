# File Explorer — Security and privacy

File Explorer is designed so that it **cannot** damage your files and **does not** send anything about
them anywhere. This page says how, and what is stored in your browser.

## Read-only by construction

Version 1 has no code that changes files or folders. In particular it does not implement creating,
deleting, moving, renaming, editing, overwriting, changing permissions of, executing or running any
file, and it never requests read-write access.

| Layer | Guarantee | Checked by |
| --- | --- | --- |
| Folder picker | `showDirectoryPicker({ mode: "read" })` only. | E2E mock records the requested mode. |
| Permissions | Only `queryPermission` / `requestPermission` with `{ mode: "read" }`. | E2E mock records any `readwrite` query or request. |
| JavaScript (`wwwroot/js/explorer`) | Uses only `entries()`, `getDirectoryHandle()`, `getFileHandle()` (without `create`), `getFile()`, `isSameEntry()` and the permission calls above. | Unit test that statically scans the modules for `createWritable`, `removeEntry`, `move(`, `create: true` and `readwrite`. |
| C# API | `IReadOnlyFileSystem` has no write members; every service takes that interface. | Reflection tests on the API surface. |
| UI | No command, menu item or button offers to delete, rename, create, move or edit a user file. ("Remove" applies only to bookmarks, tabs and mounted locations in the app.) | bUnit sweep of the command registry and components; E2E palette search. |
| Runtime | Every E2E workflow ends by asserting that the mocked file system recorded **no write attempt**. | Playwright suite. |

The browser-level read permission is the strongest guarantee: even a bug in File Explorer could not
write through a handle the browser granted for reading only.

**Downloads and Notepad** use copies. `Ctrl+S` streams the file's bytes into a browser download;
"Open a copy in Notepad" hands Notepad the text, not the handle, so Notepad can only "Save as".

## Everything stays local

- All listing, indexing, searching and previewing happens in the browser tab, in WebAssembly and
  JavaScript. There is no server component.
- File names, folder listings, indexes and file contents are **never uploaded**. File Explorer makes
  no network requests of its own after the app has loaded (the app's own static files come from the
  site it is hosted on).
- No analytics, telemetry, ads, fonts or other third-party scripts are loaded on the page.
- Nothing about your files is written to the browser console. The only console output is a storage
  warning with the error type (for example `QuotaExceededError`), never a name or path. Errors about
  files are shown in the UI only.

## Untrusted content

- File names are rendered as text, never as markup. Names containing text-direction control
  characters (for example U+202E, which can make `invoice‮txt.exe` look like `invoiceexe.txt`) are
  displayed with those characters replaced by `�`. Copying uses the real name.
- **HTML, SVG, XML and scripts are shown as plain text**. Nothing from a file is inserted as HTML;
  syntax colouring builds DOM text nodes, not HTML strings.
- Images, PDFs, audio and video are shown from `blob:` URLs by the browser's own decoders and
  viewers. SVG previews show the source as text; grid thumbnails may draw an SVG through `<img>`,
  where browsers never run its scripts or load external resources. Media never autoplays. Object URLs are revoked when the
  preview closes.
- No file is ever executed, opened with another application or run as a script.
- Content-search regular expressions use a linear-time engine (or a 200 ms timeout for unsupported
  features), so a malicious pattern cannot freeze the page.

## Paths cannot escape a location

The browser gives File Explorer a handle to the folder you picked and nothing above it. On top of
that, every path inside File Explorer is `(location id, relative path)`; `EntryPath.Normalize` rejects
`..`, absolute paths, backslashes and NUL characters, and `fs.js` re-validates each segment before
resolving it from the location's handle. Typed addresses that don't resolve inside a mounted location
are rejected. Absolute paths on your computer are never known to the app.

## What is stored in this browser

| Data | Where | Contents |
| --- | --- | --- |
| Locations | IndexedDB `mounts` | Browser folder handles and display names. Not usable outside this site and browser profile. |
| Settings | localStorage | Appearance, shortcuts, search and preview options. No file names, except a startup bookmark id. |
| Bookmarks, tabs, history | IndexedDB `kv` | Relative paths and names you visited or bookmarked; usage counts. History can be turned off. |
| Search indexes (optional) | IndexedDB `index` | For each indexed location: relative paths, names, sizes, modified dates. **No file contents.** |
| Preview / content search | Memory only | Discarded when the preview or search ends. |

Clear any of it in **Settings → Privacy and data** (indexes, bookmarks, history, or everything).
Removing a location offers to remove its index and history (default on) and its bookmarks (default
off). Clearing site data in the browser removes everything.

If browser storage is unavailable (private windows in some browsers, quota exceeded), File Explorer
keeps working for the session, shows a warning, and does not pretend that settings were saved.

## Permission revocation

If you revoke access (browser site settings) or the folder disappears, the affected tabs show a clear
banner with **Reconnect** or **Relocate**. Searches mark that location as not searched. Nothing is
retried in the background; reconnecting always needs a click or key press because browsers only
show permission prompts after a user gesture.

## Reporting a problem

Security issues can be reported privately through the repository's GitHub security advisories.
