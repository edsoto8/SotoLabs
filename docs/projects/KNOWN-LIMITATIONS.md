# Projects: known limitations

## By design (from the specification)
- **One person, one browser.** No accounts, sharing, real-time sync, email or server. To move data to
  another browser or device, export a backup and import it there.
- **Scheduled work runs only while the app is open.** Overdue rules and recurring cards are checked when
  the app opens and then every minute while it is open. Nothing runs while every tab is closed. When
  occurrences were missed, only the most recent copy of a recurring card is created.
- **Data can be lost with the browser's site data.** Clearing site data, private/incognito windows and
  storage pressure can remove IndexedDB. Settings can request persistent storage, which makes the browser
  less likely to evict data, but regular backups are the real protection.

## Current limitations
- **Undo history is in memory only.** It is cleared when the page reloads and when data is reloaded
  because of a change in another tab. "Remove unused attachment files" also clears it, because undoing
  could bring back a card whose file is gone.
- **Undo can be refused** when a later automatic change depends on the step. For example, a recurring copy
  was created in a list you now try to un-create. The app says so, and you can move or delete the
  dependent card first.
- **Unused attachment files** are removed automatically only when they are older than 7 days, so that
  other open tabs are never affected. *Remove unused attachment files* in Settings removes them all at once.
- **Undoing an import keeps its activity entries.** Activity is append-only. The imported cards, lists and
  boards are removed, but the "created" entries stay in the deleted boards' history until those boards
  are deleted.
- **Two tabs editing the same record at the same moment.** If two tabs change the same card within the
  250 ms save window, the second save is refused and a banner offers to load the latest data. That tab's
  last change is then lost rather than merged.
- **No drag-to-reschedule** in the Calendar and Timeline views. Dates are changed in the card dialog, the
  Table view or by a rule.
- **Large boards:** opening a board with 1,000 cards takes about a second, and "Show all" in the Table view
  renders every row (see [PERFORMANCE.md](PERFORMANCE.md)). Lists are not virtualized.
- **CSV dates** in the form `01/02/2026` are read month-first (US style). ISO dates (`2026-02-01`) are
  never ambiguous.
- **Trello imports:** files attached in Trello become links to trello.com (the files are not downloaded),
  and members, Power-Ups and stickers are skipped. See [TRELLO-IMPORT.md](TRELLO-IMPORT.md).
- **Attachments** are stored inside the browser and count against its storage quota. A full backup with
  attachments contains them as base64, so the file is about a third larger than the attachments
  themselves.
- **Text previews** show about the first 200 KB of a text file. Other file types can only be downloaded.
- **Browsers tested:** automated tests run in Chromium (desktop and phone emulation) only. Firefox and
  Safari were not tested. See [BROWSER-COMPATIBILITY.md](BROWSER-COMPATIBILITY.md).
- **Language:** English only. Dates and numbers use the browser's locale.
