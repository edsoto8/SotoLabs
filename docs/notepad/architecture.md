# Architecture

Notepad is one routable page (`/notepad`). It is backed by C# services that hold the document model
and all of the format logic, and by three small JavaScript modules for the browser APIs that Blazor
can't reach.

```
Pages/NotepadPage.razor(.cs)        orchestration: commands, menus, prompts, open/save flows
  ├─ Notepad/Components/*.razor     tab bar, menu bar, popup menus, find panel, status bar, dialogs
  ├─ Notepad/Services/*.cs          business logic (pure C#, unit-tested)
  │    EncodingService              detect / decode / encode, unrepresentable-character scan
  │    LineEndingService            detect (incl. mixed), normalize, convert
  │    SearchService                literal find, count, replace-all, line/column math
  │    DocumentService              tabs: order, active tab, closed-tab stack
  │    SessionService               session metadata (JSON) + debounced saves to IndexedDB
  │    SettingsService              preferences in localStorage
  │    KeyboardShortcuts            the shortcut table (sent to JS), labels for Windows and macOS
  │    EditorInteropService         typed wrapper around editor.js
  │    FileService                  typed wrapper around files.js
  │    EditorStatusStore            caret/selection state for the status bar
  └─ Notepad/Models/*.cs            NotepadDocument, NotepadSettings, EditorSession, enums
wwwroot/js/notepad/
  editor.js                         one <textarea> per tab, undo history, shortcuts, highlight, print
  files.js                          File System Access API, file input/download fallbacks, drag & drop
  storage.js                        IndexedDB, Web Locks, localStorage helpers
Layout/FullscreenLayout.razor       Notepad uses the whole window instead of the site layout
```

Services are registered in `Program.cs`. The stateless format services (encoding, line endings,
search) are singletons. Everything that holds per-page state is scoped.

## The editor

- **One `<textarea>` per document.** `editor.js` creates the textareas inside a host element that
  Blazor never renders into, and shows only the active one. Switching tabs therefore keeps each
  document's native caret, selection, scroll position and IME state. No text is copied when you
  switch tabs.
- **Text stays in the browser.** Typing never crosses into .NET. The status bar gets small state
  updates (caret, selection, length, version, undo availability), batched to one per animation frame.
  Full text goes to C# only when a command needs it (save, find, replace all, go to line). It is sent
  as raw UTF-16 bytes with a 4-byte version prefix, which avoids JSON escaping and keeps lone
  surrogates intact. C# caches one `(document, version)` copy, so repeated finds don't fetch the text
  again.
- **Custom undo history.**
  - **Why:** the browser's built-in undo of `execCommand("insertText")` was unusable on large
    documents. Pasting 100 KB into a 1 MB document took 24 s in Chromium.
  - **How edits are recorded:** each edit is taken from `input` events. A guess at the change from the
    selection before and the caret after is checked against the whole text with native string
    comparison; if it doesn't hold, a full prefix/suffix scan finds the change.
  - **How edits are applied:** with `setRangeText`.
  - **Grouping:** like Windows. Typing within 1.5 s is grouped and breaks at word boundaries and
    newlines. Backspace and Delete runs are grouped. An IME composition is one step. Replace all is
    one step.
  - **Limits:** 2,000 entries and 40 M characters per document.
- **Find highlight.** An unfocused textarea doesn't paint its selection, so a transparent mirror
  overlay draws the current match while focus stays in the Find box.
- **Commands.** `KeyboardShortcuts.cs` defines the shortcut table. `editor.js` matches key presses
  against it in a capturing listener and calls `OnCommand` in .NET. Undo and redo run synchronously in
  JavaScript. For the commands that move focus (Find, Replace, Go to line), keys typed before the new
  field has focus are buffered and handed to it, so they never land in the document.

## Text model

- **Line endings are normalized to LF inside the editor**, which is what a textarea does anyway.
  Each document records its line ending (CRLF, LF or CR) and converts on save.
- **Mixed line endings.** The original decoded text is kept (`OriginalMixedText`). An unchanged save
  writes it back exactly. A save after editing asks before converting to the dominant ending.
- **Encodings are implemented by hand** in `EncodingService`, because WebAssembly has no code pages:
  - **UTF-8:** strict validation. A file that isn't valid UTF-8 opens as ANSI. Its bytes still round-trip.
  - **UTF-16 LE/BE:** with or without a BOM (`OmitBom`). Lone surrogates are preserved.
  - **Windows-1252:** the five undefined bytes map to the matching C1 control characters, so every
    byte round-trips.
- **Before encoding,** `FindUnrepresentable` reports characters the target encoding can't store, with
  the position of the first one. The user then chooses Save as UTF-8, Save anyway (with `?`/`�`
  substitutes) or Cancel.
- **Binary-looking files** (NUL bytes) trigger a warning before opening.

## Files

`files.js` hands each picked file to .NET as an opaque token plus name, size and date. Bytes move only
when needed.

- **Saving** writes through the file's `FileSystemFileHandle` when it is writable. Without one, Save
  becomes Save As, which uses `showSaveFilePicker` or a download.
- **External changes.** Before every save, and when the window regains focus, the file's
  `lastModified` and size are compared with what was loaded. If they differ, an info bar offers
  Reload, or the save asks before overwriting.
- **Drag and drop** uses `DataTransferItem.getAsFileSystemHandle()` where it is available, so dropped
  files can be saved in place.
- **New window** opens `/notepad?window=w-xxxx` in a popup. Picked files are handed over through a
  short-lived IndexedDB record; records that are never collected are pruned after 10 minutes.

## Session recovery

- **Two stores.** Metadata (tabs, order, active tab, per-tab state, closed tabs) is JSON in the
  IndexedDB store `sessions`. Text, view state and file handles are kept per document in the stores
  `texts`, `views` and `handles`.
- **When it writes.** Text is written 800 ms after typing stops (3 s for documents over 1 MB), and
  metadata 400 ms after a change.
- **On page hide,** edits that are still waiting are also written synchronously to localStorage
  (documents up to 1 M characters). This is because an IndexedDB write started while the page is
  closing may never complete. On restore the newer copy is used.
- **The unsaved flag is stored with the text,** so a tab restores with the right modified state even
  when the metadata is older.
- **One session per browser tab.** Each tab owns its session through a Web Lock
  (`sotolabs-notepad:<key>`). The first tab uses `main`; further tabs and windows get `w-xxxx` keys,
  which are kept in the URL so a refresh restores the same tabs. Sessions of other windows that are
  unused for 30 days are removed, unless they are still open.
- **Pruning.** Unreferenced documents are removed after each metadata save. Pruning never touches
  records written after the snapshot it is based on, and an empty list never prunes.
- **Turning recovery off** deletes the window's stored data. With recovery off, closing the browser
  tab or navigating to another page of the site asks before discarding unsaved text.

## Rendering and security

- **No HTML from content.** Document text, file names and messages are rendered as text: there is no
  `MarkupString` or `innerHTML`. The print frame fills a `<pre>` through `textContent`.
- **Nothing leaves the device.** No network calls are made with document content, and diagnostics
  never include it: storage errors log only the error name and message.
- **Permissions are requested only on use.** File handles ask for write permission only when you
  save. The clipboard is read only when you choose Paste from a menu.
- **Clearing data is complete.** Clearing session data removes the IndexedDB records and the
  localStorage copies. Clearing site data in the browser removes everything.

## Decisions and trade-offs

| Decision | Why |
| --- | --- |
| Native `<textarea>`, no Monaco or CodeMirror | Required by the brief. It gives native IME, spellcheck, accessibility and mobile behaviour. |
| Business logic in C# and browser APIs in JS | Logic is testable with xUnit/bUnit. JS is limited to what Blazor can't do. |
| Custom undo instead of the browser's | `execCommand` was far too slow on large documents, and programmatic edits must be undoable. |
| LF inside, endings applied on save | Matches textarea behaviour. Mixed files are preserved until edited. |
| Hand-written encoders | WebAssembly has no Windows-1252, and exact byte round-trips need control over BOMs and invalid bytes. |
| Status bar subscribes to its own store | Caret moves re-render only the status bar, not the page. |
| Size limits: warn above 5 MB, refuse above 20 MB | Beyond this, Chromium's own textarea makes typing slow (see [performance](performance.md)). |
