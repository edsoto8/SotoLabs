# Notepad

A plain-text editor modelled on Windows 11 Notepad, built with Blazor WebAssembly and part of the
SotoLabs site at `/notepad`. It runs entirely in the browser: files are opened and saved on your
device, and nothing is uploaded.

![Notepad in the light theme](screenshots/light.png)

## What it does

- **Tabs.** Each tab keeps its own text, caret, scroll position, undo history, encoding and line ending.
  You can reorder tabs (drag, context menu or Ctrl+Shift+←/→), rename untitled tabs, close other or all
  tabs, and reopen closed tabs (Ctrl+Shift+T). Unsaved tabs show a dot.
  Until it is saved, an untitled tab is named after the first words of its text, without formatting,
  and Save As suggests that name.
- **Files.**
  - **Open, Save, Save As and Save all.** These use the File System Access API where the browser has it.
    Elsewhere, Open uses a file chooser and Save downloads a copy; the menu then says "Save (download)",
    so downloading is never mistaken for saving.
  - **Other ways in.** Drag and drop, and recent files.
  - **Safety checks.** Warnings before overwriting, detection of changes made by other programs, and a
    prompt for unsaved changes on close.
- **Encodings.** UTF-8, UTF-8 with BOM, UTF-16 LE/BE (with or without a BOM) and ANSI (Windows-1252).
  - **On open:** the encoding is detected, and you can change it or reopen the file with another encoding.
  - **Byte-exact saving:** an unchanged file saves back to the same bytes.
  - **No silent corruption:** you're warned before characters that the chosen encoding can't store
    would be lost.
- **Line endings.**
  - Windows (CRLF), Unix (LF) and Macintosh (CR) are detected, preserved and convertible.
  - Files with mixed line endings are kept byte-for-byte until you edit them, and then Notepad asks
    before converting.
- **Editing.**
  - **Undo/redo:** per document, multi-level, with Windows-like grouping of typing.
  - **Clipboard:** cut, copy and paste (plain text only).
  - **Text tools:** Find (with match count, match case, wrap around and a literal search), Replace and
    Replace all (one undo step), Go to line, and Time/Date (F5).
  - **Input:** IME composition, spellcheck and autocorrect toggles, and a context menu.
- **View.** Zoom from 25 to 500% (Ctrl+±, Ctrl+0, Ctrl+wheel), word wrap and a status bar showing
  Ln/Col, characters, zoom, line ending and encoding.
- **Settings.**
  - **Appearance and editing:** light, dark or system theme; font family, style and size with a
    preview; tab width; defaults for new files.
  - **Startup:** restore the last session or start with a new tab; open files in a new tab or in a
    new window.
  - **Privacy:** clear recent files, clear session data, reset preferences.
- **Session recovery.**
  - **What is kept (in IndexedDB):** open tabs, unsaved text, tab order, the active tab, encodings,
    caret and scroll positions, and recently closed tabs.
  - **Your control:** it can be turned off or cleared.
  - **Not saving:** the app never presents recovery as saving.

## Documents

| Document | Contents |
| --- | --- |
| [Architecture](architecture.md) | Components, services, JavaScript modules, data flow and key decisions |
| [Development plan](development-plan.md) | Milestones and how the work was verified |
| [Feature parity](feature-parity.md) | Checklist against Windows 11 Notepad |
| [Browser compatibility](browser-compatibility.md) | What works where, and the fallbacks |
| [Performance](performance.md) | Measurements from 1 KB to 25 MB, and the size limits |
| [Known limitations](known-limitations.md) | What is different from the desktop app |
| [Deployment](deployment.md) | Build, test and publish to GitHub Pages |

## Run and test

```bash
dotnet run --project src/SotoLabs          # then open http://localhost:5xxx/notepad
dotnet test SotoLabs.slnx                  # 707 unit and component tests (xUnit + bUnit)
scripts/e2e.sh                             # publishes Release and runs 43 browser tests (Playwright)
```

`scripts/e2e.sh` needs Node.js 20+ and Playwright with Chromium. If they aren't installed, run
`npm install --prefix tests/e2e` and then `npx --prefix tests/e2e playwright install chromium`.

## Screenshots

| | |
| --- | --- |
| ![Dark theme](screenshots/dark.png) | ![Find and replace](screenshots/find-replace.png) |
| Dark theme | Find and replace with match count |
| ![File menu](screenshots/file-menu.png) | ![Encoding menu](screenshots/encoding-menu.png) |
| File menu | Encoding menu in the status bar |
| ![Settings](screenshots/settings.png) | ![Save changes prompt](screenshots/save-changes.png) |
| Settings | Unsaved-changes prompt |

<img src="screenshots/mobile.png" alt="Notepad on a phone-sized screen" width="260">
