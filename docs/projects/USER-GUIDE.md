# Projects: user guide

Projects is a private project board that runs in your browser. Open **Projects** from the SotoLabs menu.
Everything you create is saved **in this browser only**. Nothing is uploaded. Use backups (Settings &
data) to keep a copy or to move to another browser.

![Board](screenshots/02-board-light.png)

## The basics

- **Workspaces** group boards (for example "Personal" and "Work"). Create one with **Create → Workspace**
  or the **+** next to *Workspaces* in the sidebar.
- **Boards** hold lists of cards. Create one with **Create → Board**: pick a workspace, a name, a color and
  a template (or start blank).
- **Lists** are the columns. Add one with **Add another list** at the end of the board. Click a list's
  name to rename it. Its **⋯** menu can copy, move, sort, collapse and archive the list, move or archive
  all its cards, and set a work-in-progress (WIP) limit. The list is highlighted when it goes over its
  limit.
- **Cards** are tasks. Click **Add a card** at the bottom of a list, type a title and press **Enter**. The
  box stays open so you can add the next card right away. Press **Esc** when you are done.

The first time you open Projects, it creates a *Personal* workspace with a *Getting Started* board that
walks you through the basics.

## Moving things

- **Drag** a card to another place or list, or drag a list by its header. Near the edges, the board
  scrolls by itself. Press **Esc** while dragging to cancel.
- **On a phone or tablet**, press and hold a card for a moment, then drag. A quick swipe scrolls instead.
- **With the keyboard**, focus a card (Tab or the arrow keys) and press **Shift + arrow keys** to move it.
  On a list title, **Shift + ←/→** moves the list.
- **Move… / Copy…** in a card's dialog or right-click menu sends it to any list on any board, at any
  position.

## Card details

Click a card (or focus it and press **Enter**) to open it. Changes save automatically.

![Card dialog](screenshots/03-card-dialog.png)

- **Title**: click it to edit; **Enter** saves.
- **List**: the "in list" menu moves the card within its board.
- **Labels**: pick board labels or create a new one. Manage all labels from the board menu → *Labels*.
- **Priority**: None, Low, Medium, High or Critical.
- **Dates**: start date, due date and an optional due time. Cards show *Overdue*, *Due soon* or
  *Complete*. How many days count as "soon" is set in the board settings.
- **Description**: supports lightweight Markdown: `# heading`, `**bold**`, `*italic*`, `~~strike~~`,
  `` `code` ``, lists, `- [ ] task lists`, `> quotes` and links. Press **Ctrl+Enter** to save. If you
  close the dialog without saving, your draft is kept and offered next time.
- **Subtasks**: when a card is a ticket, its subtasks are the work that has to happen for it. Type in
  *Add a subtask…* and press **Enter** (paste several lines to add several; `- [x] done item` adds it as
  done). Each subtask has a status (*To do*, *In progress*, *Done*), optional Markdown notes and a due
  date: click its title to edit them. Drag the handle to reorder, or turn a subtask into its own card.
  If you have been writing to-dos as a comment, use **Convert to subtasks** on that comment. The card on
  the board shows how many subtasks are done.
- **Checklists**: add as many as you like. Drag items to reorder them, hide completed items, give items
  due dates, copy items from another checklist, or turn an item into its own card.
- **Attachments**: upload images, documents, text files and archives (up to 10 MB each by default), or add
  links. Images show thumbnails, and images and text files can be previewed. GitHub issue, pull request
  and repository links are recognized.
- **Custom fields**: text, number, date, checkbox, dropdown or URL fields defined per board (board menu →
  *Custom fields*).
- **Comments** and **Activity**: notes you add, and a history of what changed.
- **Cover**, **Repeat** (recurring card), **Mark complete**, **Duplicate**, **Copy link**, **Archive**.

## Views

Switch between **Board**, **Table**, **Calendar**, **Timeline** and **Dashboard** at the top of a board.
Filters apply to every view.

| | |
|---|---|
| ![Table](screenshots/04-view-table.png) | ![Calendar](screenshots/04-view-calendar.png) |
| ![Timeline](screenshots/04-view-timeline.png) | ![Dashboard](screenshots/04-view-dashboard.png) |

- **Table**: every card in rows. Click a column header to sort, and edit title, list, priority, dates and
  completion in place.
- **Calendar**: cards on their due dates, by month or week. Click a card to open it.
- **Timeline**: bars from start date to due date, grouped by list. Zoom by week, month or quarter.
- **Dashboard**: totals, overdue and due-soon counts, completion, and breakdowns by list, label, priority
  and due state, plus weekly trends.

## Finding things

- **Search** (`/` or the search box): finds boards and cards by title, description, subtasks, checklist items,
  comments and labels across all boards. Tick *Include archived* to search the archive too.
- **Filter** (`F` or the Filter button): narrow a board by keyword, labels, priority, completion, due
  date, checklist, open subtasks, attachments, recent updates and custom fields. The board shows how many cards match.
  **Clear all filters** resets it.

## Templates

When you create a board, you can start from a template:

- Software Development
- Personal Task Management
- Project Management
- Learning Roadmap
- Weekly Planning
- Bug Tracking

To make your own template, open a board's menu → **Save as template**. You can include the board's cards
or keep only its structure (lists, labels, custom fields and rules). Rename or delete your templates in
Settings & data.

## Automation

Board menu → **Automation rules**. A rule says *when* something happens, *then* do something:

- **When** a card enters or leaves a list, is marked complete, has its whole checklist done, or becomes
  overdue,
- **then** mark it complete or incomplete, add or remove a label, set its due date N days from today, or
  move it to a list.

For example, new boards come with "when a card enters Done, mark it complete" and "when a card leaves
Done, mark it incomplete". A rule acts once per card per change, so rules cannot loop. Undo reverts your
change together with everything the rules did because of it.

**Recurring cards:** open a card → **Repeat** to create a copy every day, week, month, on chosen
weekdays, or every N days, in a list you choose. Copies are created when Projects is open: it checks when
it starts and every minute. Nothing happens while the app is closed. If several dates were missed, only
the latest copy is created.

## Undo, archive and delete

- **Undo** with **Ctrl/Cmd+Z** or the ↶ button; **redo** with **Ctrl/Cmd+Shift+Z**, **Ctrl+Y** or ↷.
  The history lasts until you reload the page.
- **Archive** hides a card, list, board or workspace but keeps it. The **Archive** page (sidebar) lists
  everything archived, with search, **Restore** and **Delete permanently**. Deleting a board or workspace
  asks you to type its name.

## Your data

Open **Settings & data** from the sidebar.

![Settings](screenshots/08-settings-dark.png)

- **Theme**: System, Light or Dark (also from the theme menu in the header). **Compact cards** shows smaller
  cards.
- **Storage**: whether everything is saved, how much space Projects uses, and a button to ask the browser
  to keep the data permanently (*persistent storage*). *Remove unused attachment files* frees space.
- **Limits**: the largest allowed attachment (1–50 MB) and how many undo steps to keep.
- **Backup**: *Download full backup (with attachments)* or *Data only (smaller)*. Do this regularly. A
  browser can lose site data, for example when you clear browsing data.
- **Import**: choose a backup, a board or workspace export, or a Trello board JSON export. You first see a
  preview with counts and warnings. Then either:
  - **Import as copies** into a workspace you pick. Your existing data is not touched, and the import is
    one undo step.
  - **Replace all my data with this backup…** Type `REPLACE` to confirm. A backup of your current data is
    downloaded first unless you untick that option.
- **CSV**: from a board's menu, *Export cards (CSV)* or *Import cards from CSV…*. The import lets you map
  columns and shows a preview.
- **Delete all project data in this browser…**: type `DELETE` to confirm.

Header status: **Saved** means your changes are stored in the browser. *Saving…* means they are about to
be. If saving fails, a message explains why and offers **Try again**. If you have Projects open in two
tabs, changes in one appear in the other.

## Keyboard shortcuts

Press `?` to see them in the app.

| Key | Action |
|---|---|
| `/` | Search |
| `N` | New card in the focused card's list (or the first list) |
| `F` | Open or close filters |
| `Esc` | Close the innermost popup, dialog or panel; cancel a drag or an edit |
| `Enter` | Open the focused card; save a title |
| `Ctrl/Cmd+Enter` | Save a description or comment |
| `↑ ↓ ← →` | Move focus between cards and lists |
| `Shift + arrows` | Move the focused card (or list) |
| `Space` | Mark the focused card complete or incomplete |
| `Ctrl/Cmd+Z` | Undo |
| `Ctrl/Cmd+Shift+Z`, `Ctrl+Y` | Redo |
| `?` | Show shortcuts |

Shortcuts are paused while you type in a text box.
