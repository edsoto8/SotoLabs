# File Explorer

A keyboard-first, **read-only** file explorer for folders on your own computer, running entirely in
the browser at `/explorer` in SotoLabs. No server, no uploads, no account.

![File Explorer](screenshots/overview-light.png)

- **Browse** any number of folders you choose, with a tree, breadcrumbs, an editable address bar,
  tabs, dual panes and details / list / grid / column views.
- **Do everything from the keyboard**: command palette (`Ctrl+K`), Quick Open (`Ctrl+P`), type-ahead,
  `F6` region cycling, configurable shortcuts, optional Vim keys.
- **Find files fast**: fuzzy names, operators (`ext:`, `size:`, `modified:`, `type:`, `path:`),
  an optional metadata index, opt-in content search — always saying what was and wasn't searched.
- **Preview safely**: text and code, CSV, images, PDF, audio and video; HTML and SVG as text.
- **Never change your files**: read-only permission, no write code, verified by tests.

## Documentation

| Document | Contents |
| --- | --- |
| [User guide](user-guide.md) | How to add folders, navigate, search, preview, bookmark and configure |
| [Keyboard shortcuts](keyboard-shortcuts.md) | Every default shortcut on Windows/Linux and macOS, Vim keys |
| [Search syntax](search-syntax.md) | Scopes, operators, content search, completeness, Quick Open |
| [Security and privacy](security-privacy.md) | Read-only guarantees, local processing, what is stored |
| [Browser compatibility](browser-compatibility.md) | Feature matrix and what was actually tested |
| [Performance](performance.md) | Measured benchmarks and limits |
| [Architecture](architecture.md) | Code structure, data flow, design principles |
| [Known limitations](known-limitations.md) | Browser-imposed and current limitations |
| [Deployment](deployment.md) | GitHub Pages, local checks |
| [Roadmap](roadmap.md) | Future improvements |
| [Development progress](development-progress.md) | Milestones, decisions, fixed defects, open items |

## Screenshots

| | |
| --- | --- |
| ![Command palette](screenshots/command-palette.png) Command palette (`Ctrl+K`) | ![Quick Open](screenshots/quick-open.png) Quick Open (`Ctrl+P`) |
| ![Quick Look](screenshots/quick-look-sql.png) Quick Look (`Space`) | ![CSV preview](screenshots/quick-look-csv.png) CSV preview |
| ![Size search](screenshots/search-size.png) `size:>1MB` across all locations | ![Content search](screenshots/content-search.png) Content search with matching lines |
| ![Dual pane, dark](screenshots/dual-pane-dark.png) Dual pane, dark theme | ![Column view](screenshots/columns-dark.png) Column view |
| ![Analysis](screenshots/analysis.png) Folder analysis | ![Help](screenshots/help-shortcuts.png) Searchable shortcut reference |
| ![Settings](screenshots/settings.png) Settings | ![Compatibility](screenshots/compatibility.png) Compatibility check without folder access |

Screenshots use synthetic folders served by the test-only picker mock; no personal files.

## Tests

```bash
dotnet test SotoLabs.slnx                      # unit (xUnit) and component (bUnit) tests
scripts/e2e.sh                                 # Release publish + Playwright browser tests (Chromium)
node tests/e2e/bench/explorer-workflows.js     # keyboard workflows A–H (after a publish)
```

Last run (2026-12-17): 1,991/1,991 .NET tests, 68/68 browser tests (23 of them File Explorer)
on two consecutive runs, and all 8 keyboard workflows.

The browser tests replace `showDirectoryPicker` with a test double backed by the Origin Private
File System and fail if anything attempts to write. The real OS picker and permission prompts are
not exercised by automated tests.
