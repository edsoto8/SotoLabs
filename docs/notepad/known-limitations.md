# Known limitations

These are the places where a browser can't match the desktop app, or where the app deliberately
stops short.

## Files

- **Saving in place needs the File System Access API** (Chrome, Edge, Opera on desktop). In Firefox,
  Safari and on mobile, Save downloads a copy, and the browser decides where it goes. The menu says
  "Save (download)" so this is never mistaken for saving the original file.
- **Restored tabs reconnect to their files only in Chromium.** After a refresh, Chromium restores the
  file handle but asks for write permission again on the first save. That prompt is the browser's,
  and it can't be skipped. Other browsers restore the text but not the connection to the file, so
  Save becomes a download.
- **Recent files** can be reopened directly only where handles can be stored (Chromium). Elsewhere,
  choosing an entry says the browser can't reopen files automatically, and shows the Open dialog.
- **External changes are checked when the window gets focus and before saving,** not continuously.
  Browsers don't provide file-change notifications to web pages.
- **Size limit.** Files over 20 MB are refused, and files over 5 MB ask first. Typing in a
  multi-megabyte textarea is slow in every browser (see [performance](performance.md)).
- **Binary files** can be opened after a warning, but they are shown as text. Saving a file that
  contained invalid UTF-8 keeps its bytes, because it is opened as ANSI.
- **Mixed line endings** are kept exactly only until the document is edited. After an edit, saving
  converts everything to one line ending, after asking.

## Encodings

- **Only UTF-8 (with and without BOM), UTF-16 LE/BE and Windows-1252 are supported.** Other code
  pages such as Shift-JIS or GB18030 are not detected. Such files open as ANSI and still round-trip
  byte for byte.
- **Detection without a BOM is heuristic.** BOM-less UTF-16 needs a strong pattern of zero bytes, and
  very short files may be read as UTF-8 or ANSI. Use "Reopen with encoding" to correct it.

## Editing and keyboard

- **Some shortcuts belong to the browser.** In a normal browser tab, Chrome and Edge don't let a page
  use Ctrl+N, Ctrl+Shift+N, Ctrl+W, Ctrl+T, Ctrl+Shift+T, Ctrl+Tab or Ctrl+Shift+Tab, and Firefox
  reserves most of them too. Notepad handles them wherever the browser passes them on, and the same
  commands are always in the File menu and the tab context menu. Alt+PageDown/PageUp switch tabs
  everywhere except macOS. In Chrome, Ctrl+W closes the browser tab. With session recovery on, your tabs come
  back when you reopen Notepad; with it off, the browser asks first if anything is unsaved.
- **Paste from a menu needs clipboard permission.** Chromium asks once; Firefox and Safari show a
  paste button. Ctrl+V always works.
- **Autocorrect is a hint.** The `autocorrect` attribute is honoured only by Safari and mobile
  keyboards. Spellcheck uses the browser's dictionary.
- **There is no right-to-left reading order toggle,** and no "Search with Bing".
- **The undo history** is limited to 2,000 steps and 40 M characters per document, and it isn't kept
  across a refresh.
- **On touch screens** the browser's own context menu is used instead of Notepad's.

## Session recovery

- **Stored per browser profile, for this site only.** Data is not encrypted beyond what the browser
  does, so anyone with access to the browser profile can read recovered text. Turn session recovery
  off, or use Clear session data, on shared computers.
- **Private browsing and storage quotas** may prevent recovery. The app then says so, and asks before
  closing tabs with unsaved text.
- **Each browser tab or popup has its own session.** Notepad open in two tabs gives two independent
  sets of documents. A tab whose session belongs to another open tab starts a new one, and keeps it in
  the URL (`?window=…`).
- **Reconnecting restored files is not covered by the automated tests.** The tests replace the file
  system with an in-memory mock, and its handles can't be stored in IndexedDB. Reconnecting relies on
  Chromium's documented support for storing `FileSystemFileHandle` objects in IndexedDB. If a handle
  can't be restored, the tab keeps its text and Save asks for a location.

## Testing coverage

The browser tests run in Chromium only. Firefox and Safari behaviour is inferred from which APIs they
provide and from the fallback paths (see [browser compatibility](browser-compatibility.md)).
