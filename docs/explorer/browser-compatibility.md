# SotoExplorer — Browser compatibility

SotoExplorer detects features at runtime and never simulates one that is missing. **Help → Browser
support** (or the palette command "Browser compatibility status") shows what the current browser
supports.

## Matrix

Desktop browsers, current versions at the time of writing (late 2026). "Snapshot" means the
`<input webkitdirectory>` fallback: a one-time list of the folder's files that does not update.

| Capability | Chrome / Edge (desktop) | Opera, Brave, Vivaldi (Chromium) | Firefox | Safari (macOS) | Mobile browsers |
| --- | --- | --- | --- | --- | --- |
| Live folder access (`showDirectoryPicker`, read mode) | ✅ | ✅ (Brave: may need enabling in settings) | ❌ → snapshot | ❌ → snapshot | ❌ (Android Chrome: not supported for directories) |
| Remember folders across reloads (handles in IndexedDB) | ✅ (permission asked again after reload, unless the browser keeps it) | ✅ | ❌ | ❌ | ❌ |
| Folder snapshot (`webkitdirectory`) | ✅ | ✅ | ✅ | ✅ | Varies |
| Drag and drop a folder to add it | ✅ (`getAsFileSystemHandle`) | ✅ | ❌ | ❌ | ❌ |
| Bookmarks, settings, tabs, indexes (IndexedDB) | ✅ | ✅ | ✅ | ✅ | ✅ |
| Image preview | ✅ | ✅ | ✅ | ✅ (+ HEIC) | ✅ |
| PDF preview (built-in viewer) | ✅ | ✅ | ✅ | ✅ | Usually opens externally |
| Audio / video preview | Formats per browser | Formats per browser | Formats per browser | Formats per browser | Formats per browser |
| Find-in-preview highlighting (CSS Highlight API) | ✅ | ✅ | ✅ | ✅ | ✅ |
| Keyboard lock in full screen (lets `Ctrl+T`/`Ctrl+W` reach the app) | ✅ | ✅ | ❌ (use `Alt+T`/`Alt+W`) | ❌ | — |
| Clipboard (copy names and paths) | ✅ | ✅ | ✅ | ✅ | ✅ |

Chrome and Edge are the primary targets. Everything except live folder access, remembered folders,
drag-and-drop of folders and keyboard lock works in Firefox and Safari using snapshots.

## What was tested

| Browser | How | Result |
| --- | --- | --- |
| Chromium (Playwright 1.63, headless, Linux) | Automated end-to-end suite and benchmarks, with `showDirectoryPicker` **mocked** by an OPFS-backed test double (`tests/e2e/explorer-fs-mock.js`) | See [development progress](development-progress.md) |
| Google Chrome stable (headless, GitHub Actions `ubuntu-latest`) | The SotoExplorer end-to-end tests in CI (`E2E_CHANNEL=chrome`), same mocked picker. Playwright's Chromium crashes itself on GitHub's runners when an explorer page is reloaded (a browser bug; it does not happen elsewhere) | Used in CI |
| Chromium with `showDirectoryPicker` removed | Automated: page loads, offers snapshots, compatibility screen reports the missing API | Pass |
| Chrome/Edge with the real OS picker and real permission prompts | **Not tested automatically.** OS dialogs cannot be driven from Playwright. | Manual check recommended before release |
| Firefox, Safari | **Not tested.** The matrix above for these browsers is based on their documented API support, not on test runs. | — |

## Requirements

- A secure context (HTTPS or `localhost`); GitHub Pages serves HTTPS.
- WebAssembly and ES modules (all current browsers).
- About 15 MB of download on first visit for the SotoLabs app (shared with the other pages), cached
  afterwards.

## Notes per browser

- **Chrome / Edge.** After a reload, locations show "Reconnect" until you allow access again; recent
  versions can remember the permission ("Allow on every visit"), in which case locations reconnect
  without a prompt.
- **Firefox / Safari.** Snapshots hold the file list (and `File` objects) in memory for the session;
  they are not stored across reloads, so add the snapshot again after reloading. Very large snapshots
  (hundreds of thousands of files) take time to build because the browser reads the whole tree at once.
- **Private windows.** Some browsers limit IndexedDB; SotoExplorer works for the session and warns
  that nothing will be remembered.
