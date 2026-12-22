# Projects: feature checklist

Status of each area of the specification. ✅ means implemented and working in the app, with the tests
that cover it in brackets. ⚠️ means implemented with a limitation (see
[KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md)).

Test abbreviations: **U** = xUnit core tests (`tests/SotoLabs.Projects.Tests`), **C** = bUnit component
tests (`tests/SotoLabs.Projects.Components.Tests`), **E** = Playwright end-to-end tests
(`tests/SotoLabs.Projects.E2E`).

## Workspaces
- ✅ Create, rename, describe, set an icon and color, reorder (sidebar), duplicate [U WorkspaceTests, E shortcuts]
- ✅ Archive and restore; delete permanently (typed confirmation) [U ArchiveTests, E shortcuts]
- ✅ First run creates a "Personal" workspace with a starred "Getting Started" board [E navigation]
- ✅ Export a workspace as JSON [U ImportExportTests]

## Boards
- ✅ Create blank or from a template, in any workspace [E shortcuts: all 6 built-in templates]
- ✅ Rename, describe, background color or background image (stored locally) [U BoardTests]
- ✅ Star or unstar; starred and recently viewed sections on the home page [E shortcuts, C]
- ✅ Duplicate, move to another workspace, archive, restore, delete [U BoardTests, ArchiveTests]
- ✅ Save as a custom template; rename and delete custom templates in Settings [U TemplateTests]
- ✅ Export a board as JSON or its cards as CSV; import cards from CSV [U CsvTests, E data]
- ✅ Board settings: default view, card badges, how many days count as "due soon"

## Lists
- ✅ Default lists Backlog, To Do, In Progress, Review, Done [U Defaults]
- ✅ Add, rename inline, reorder (drag, Shift+←/→, Move list…), copy, move to another board [U ListTests, E dnd]
- ✅ Work-in-progress limits with an over-limit indicator [U ListTests, C]
- ✅ Collapse and expand [U ListTests]
- ✅ Sort by title, priority, due date, created or updated time (a one-time reorder, undoable) [U ListTests]
- ✅ Move all cards to another list; archive all cards; archive, restore, delete a list [U ListTests]

## Cards
- ✅ Quick add (Enter adds and keeps the composer open; titles never merge) [E cards]
- ✅ Title, Markdown description with autosave and draft preservation [U MarkdownTests, E cards]
- ✅ Labels (board-level, 10 colors, create from the card), priority None–Critical [U LabelTests, PriorityTests]
- ✅ Start date, due date and optional due time; overdue, due-soon and complete states [U DueDateTests]
- ✅ Mark complete [U CardTests]
- ✅ Subtasks: the work items of a card (card = ticket). Status (to do, in progress, done), Markdown notes,
  due date, drag or arrow reorder, add several at once (list markers and `[x]` boxes understood), convert a
  comment to subtasks, convert a subtask to a card; progress badge on the card, table column, "has open
  subtasks" filter, search, CSV columns, copy/template/recurrence/import support [U SubtaskTests, C CardDialogTests,
  C CardTileTests, E subtasks]
- ✅ Checklists: several per card, reorder items, hide completed, item due dates, copy items from another
  checklist, convert an item to a card [U ChecklistTests]
- ✅ Attachments: files (allow-list of types, size limit), image thumbnails, image and text preview,
  download, remove with undo; SVGs are previewed as PNGs so they never run script; links, with GitHub issue,
  PR and repository links recognized [U LinkTests, ReviewFixTests, E cards]
- ✅ Comments: add, edit, delete [U CardTests]
- ✅ Custom fields: text, number, date, checkbox, dropdown, URL, optionally shown on the card [U CustomFieldTests]
- ✅ Cover color [U CardTests]
- ✅ Activity history per card and per board (append-only) [U CardTests, ActivityText]
- ✅ Move or copy to any list on any board, at a chosen position [U CardTests, E cards]
- ✅ Duplicate, copy link (deep link `?card=`), archive, restore, delete [E cards]
- ✅ Card numbers (#n per board)

## Drag and drop
- ✅ Cards within and between lists, and lists within a board [E dnd]
- ✅ Pointer events, with mouse, pen and touch; touch drag starts with a long press so swipes scroll [E mobile]
- ✅ Ghost element, drop indicator, board and list autoscroll near edges, Escape cancels [E dnd]
- ✅ Checklist items reorder by drag
- ✅ Keyboard alternatives: Shift+arrows on a focused card or list; Move… dialogs [E dnd]
- ✅ Dropping a card where it already is records nothing [U OrderingTests]

## Search and filters
- ✅ Global search (`/`) across boards, cards, descriptions, checklists, comments and labels, with snippets;
  optionally includes archived items [U SearchTests, E shortcuts]
- ✅ Board filters (`F`): keyword, labels (any or all), no labels, priority, completion, due state (overdue,
  today, soon, this week, next week, has a date, no date), incomplete checklist, has attachments, recently
  updated, custom field values; filter count; filters apply to
  every view [U FilterTests, E shortcuts, E views]

## Views
- ✅ Kanban board
- ✅ Table: every card, sortable columns, inline edits (title, list, priority, dates, done), filters [E views]
- ✅ Calendar: month and week, today, navigation, a "no due date" section, chips open the card [E views]
- ✅ Dashboard: totals, overdue, due soon, completion, cards per list/label/priority/due state, completed
  and created per week, recent activity [E views]
- ✅ Timeline: start-to-due bars by list, week/month/quarter zoom, today marker, "not scheduled" section [E views]
- ⚠️ No drag-to-reschedule in the calendar or timeline (dates are edited in the card or table)

## Templates
- ✅ Six built-in templates: Software Development, Personal Task Management, Project Management, Learning
  Roadmap, Weekly Planning, Bug Tracking [U TemplateTests, E shortcuts]
- ✅ Custom templates from any board (lists, labels, custom fields, rules, optional cards) [U TemplateTests]

## Automation
- ✅ Rules per board: when a card enters or leaves a list, is completed, finishes its checklist, or becomes
  overdue → mark complete or incomplete, add or remove a label, set the due date in N days, move to a
  list [U AutomationTests, E dnd]
- ✅ Deterministic, no loops (each rule fires at most once per card per action, with a cap of 100 firings),
  one undo step [U AutomationTests]
- ✅ Recurring cards: daily, weekly, monthly, on chosen weekdays, every N days; target list; never
  duplicated, not even by two tabs [U RecurrenceTests]
- ⚠️ Time-based work runs when the app opens and every minute while it is open, never while it is closed

## Data management
- ✅ Undo and redo for every change (Ctrl/Cmd+Z, Ctrl/Cmd+Shift+Z, Ctrl+Y, header buttons), configurable
  depth [U UndoRedoTests, E shortcuts]
- ✅ Archive page for cards, lists, boards and workspaces, with search, restore and permanent delete [E cards]
- ✅ Full backup JSON, with or without attachment files [E data]
- ✅ Import with preview: backup, board, workspace, Trello board export; as copies into a chosen
  workspace, or "Replace all" with typed confirmation and an optional automatic backup [U ImportExportTests,
  TrelloImportTests, E data]
- ✅ CSV import with column mapping and preview; CSV export [U CsvTests, E data]
- ✅ Imported text is sanitized and never rendered as HTML [U ImportExportTests, E data, E cards]
- ✅ Storage page: save status, counts, browser usage and quota, attachment size, request persistent
  storage, remove unused files, delete all data (typed confirmation)

## Persistence
- ✅ IndexedDB, incremental debounced saves, "Saved" shown only after the transaction completes [U PersistenceBatchTests]
- ✅ Schema version and migrations [U MigrationTests]
- ✅ Several tabs: changes appear in other tabs; stale writes are refused; conflicts are shown [E data]
- ✅ Save failures are shown with a retry button; leaving the page with unsaved changes warns
- ✅ Preferences in LocalStorage

## Keyboard
- ✅ `N` new card, `F` filters, `/` search, `Esc` close (innermost first), `Enter` open the focused card,
  `Ctrl/Cmd+Z` undo, `Ctrl/Cmd+Shift+Z` redo, `?` shortcut list; arrows move focus; Shift+arrows move;
  Space toggles complete [E shortcuts, E dnd]
- ✅ Shortcuts are off while typing; browser shortcuts are not overridden

## Look and accessibility
- ✅ Light, dark and system themes; compact cards option [E navigation]
- ✅ Responsive: phone layout with a drawer menu and sideways-scrolling lists [E mobile]
- ✅ Landmarks, labelled controls, dialog focus handling, visible focus, reduced-motion support,
  forced-colors support

## Integration
- ✅ Part of the SotoLabs site: nav menu link and home page entry; the other SotoLabs pages are unchanged
  [E navigation]
- ✅ Works under the GitHub Pages base path, deep links survive a reload [E navigation]
