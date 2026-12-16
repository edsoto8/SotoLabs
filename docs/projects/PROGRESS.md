# Projects: progress

## Milestones

| # | Milestone | Status |
|---|---|---|
| 1 | Foundation: Core library (models, `ProjectStore`, change scopes, undo/redo, ordering), IndexedDB persistence with revisions and multi-tab sync, layout, SotoLabs integration | Done |
| 2 | Kanban board: lists, cards, pointer drag and drop (mouse, touch, keyboard), card dialog, checklists, labels, priorities, dates, attachments, comments, custom fields, filters, search | Done |
| 3 | Data: JSON backup/export/import with preview, Trello import, CSV import/export, migrations, sanitizing; automation rules; recurring cards; templates; archive page; settings | Done |
| 4 | Views: Table, Calendar (month/week), Dashboard, Timeline | Done |
| 5 | Quality: xUnit, bUnit and Playwright tests, performance test, QA fixes, code review, screenshots, documentation | Done |

Each milestone was built, then tested with `dotnet build` (0 warnings) and the test suites below.

## Test results (latest runs, 2026-12-16)

| Suite | Command | Result |
|---|---|---|
| Core (xUnit) | `dotnet test tests/SotoLabs.Projects.Tests` | 624 passed, 0 failed |
| Components (bUnit) | `dotnet test tests/SotoLabs.Projects.Components.Tests` | 61 passed, 0 failed |
| End to end (Playwright, Chromium desktop + Pixel 7 emulation) | `npm test` in `tests/SotoLabs.Projects.E2E` | 33 passed, 0 failed |
| Performance (Playwright) | `npm run test:perf` | passed; timings in [PERFORMANCE.md](PERFORMANCE.md) |

## Defects found and fixed during QA

- Moving all cards of a list left stale cached card lists (cache invalidation on every touched entity).
- Moving a checklist item or card down by index landed one place off (indexes are now final indexes).
- Dropping a card where it already was recorded a change and an undo step (now a no-op).
- Undo replaced objects instead of restoring them, so open dialogs held stale copies (now restored in
  place).
- "Leaves list" rules did not run when a card moved to another board.
- A deleted board's activity stayed in storage.
- Markdown formatting was applied inside bare URLs.
- GitHub links with `?` or `#` were not recognized.
- Pressing Enter in the add-card box could merge titles or insert line breaks.
- Escape inside a popover closed the whole card dialog; nested dialogs did not close on Escape.
- On phones, the sidebar covered the board (now a drawer behind a menu button).
- Opening a board wrote to it (last-opened time), which caused false "changed in another tab" conflicts.
- The sidebar did not show boards created after it was first drawn (a missing `base.OnInitialized()`
  call; now covered by a bUnit regression test).
- Dark theme: the selected view tab had light text on white.
- Keyboard shortcut dialog text overflowed its box; search snippets showed raw Markdown marks.

## Code review fixes

A separate review pass looked for security and data-loss problems. All findings were fixed and covered by
tests (`ReviewFixTests`, the SVG end-to-end test):

- **Link check bypass (high):** text like `javascript:…@host` was prefixed with `https://` and then passed
  the check while the original text was used as the link. Now `https://` is only added to text without a
  scheme, links are always rendered from the normalized URL, and imported URL fields are normalized or
  dropped.
- **SVG attachments (medium):** an SVG's blob URL opened in a new tab could run its script in the app's
  origin. SVGs are now previewed as PNGs drawn on a canvas, and raster previews use an allow-listed type.
- **File clean-up at start-up (medium):** could delete a file another open tab still needed for undo or an
  unsaved change. The automatic clean-up now only removes unreferenced files older than 7 days.
- **Edits during a reload from another tab (medium):** an edit made while the other tab's data was being
  read could be overwritten. The reload is now postponed until that edit is saved.
- **Undo across automation (medium):** undoing the creation of a list could leave a recurring copy created
  in it without a list. Undo and redo now refuse a step that would orphan records, and say why.
- **Very old recurrence dates (medium):** an imported rule dated long ago produced a stream of old copies.
  Such rules now restart from tomorrow.
- **Backup file restore (low):** embedded files now get the same extension and size checks as uploads, and
  invalid data is skipped instead of stopping the restore.
- **Forced saves (low):** revisions can no longer go backwards after "load the latest" or "replace all".
- **Monthly recurrence (low):** a card repeating on the 31st no longer drifts to the 28th after February.
