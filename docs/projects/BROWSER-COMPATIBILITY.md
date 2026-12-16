# Projects: browser compatibility

## Tested

| Browser | How | Result |
|---|---|---|
| Chromium (Playwright 1.63, desktop 1440×900) | 30 end-to-end tests plus the performance test, against the published Release build | All pass |
| Chromium emulating a Pixel 7 phone (touch, 412×839) | 3 end-to-end tests: layout, long-press drag, swipe scrolling, tap to open | All pass |

The current release of Chrome, Edge, Opera and other Chromium browsers should behave the same.

## Not tested

**Firefox** and **Safari** (macOS and iOS) were not tested: those browsers could not be downloaded in the
build environment. The app uses only standard web platform features they support (see below), so it is
expected to work, but this has not been verified. Please test them before relying on them.

## Browser features used

| Feature | Used for | Support |
|---|---|---|
| WebAssembly | Running .NET (Blazor) | All current browsers |
| IndexedDB (with Blob values) | All project data and attachments | All current browsers. Firefox private windows and some locked-down settings block it; the app then explains that storage is blocked. |
| LocalStorage | Preferences, description drafts | All current browsers |
| Pointer Events | Drag and drop with mouse, pen and touch | All current browsers |
| BroadcastChannel | Telling other open tabs about changes | All current browsers (Safari 15.4+). Without it, other tabs see changes after a reload. |
| `navigator.storage.estimate()` / `persist()` | Storage usage and persistent storage in Settings | Chromium and Firefox. Support in Safari depends on the version; where it is missing, Settings leaves the values out. |
| Clipboard API (`navigator.clipboard.writeText`) | "Copy link" | All current browsers on HTTPS or localhost. If the browser refuses, the app says "Could not copy the link". |
| `prefers-color-scheme`, `prefers-reduced-motion`, `forced-colors` media queries | System theme, less motion, Windows high-contrast mode | All current browsers |
| `URL.createObjectURL` | Downloads, image thumbnails and previews | All current browsers |

## Notes

- **Safari** may remove the data of sites you have not visited for several days (Intelligent Tracking
  Prevention), unless the site is added to the home screen. Keep backups.
- **Private windows** keep data only until the window closes.
- The app needs JavaScript and WebAssembly. Without them, the SotoLabs page shows its normal loading
  error.
