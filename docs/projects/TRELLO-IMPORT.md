# Importing Trello boards

Projects can import a **Trello board JSON export** (in Trello: board menu → *Print, export, and share* →
*Export as JSON*). The importer is `SotoLabs.Projects.Core.ImportExport.TrelloImporter`, called through
`ImportService.Preview(json)` and `ImportService.ImportAsCopies(store, preview, workspaceId)`.

A Trello file is recognized when it has no `format` property and has `lists` and `cards` arrays. The
board is always imported as a **new board** (fresh ids) into a workspace you choose. Nothing existing is
changed, and the import is a single undo step.

## Supported

| Trello | Projects | Notes |
|---|---|---|
| `name`, `desc` | Board name, description | |
| `prefs.background` / `prefs.backgroundColor` | Board color | Color names map to the palette; Trello's standard background hex colors are recognized. Image backgrounds fall back to blue. |
| `closed` (board) | Board archived | |
| `labels[{id, name, color}]` | Board labels | Colors: green, yellow, orange, red, purple, blue, sky, lime, pink map directly; `black` → gray; `_light`/`_dark` variants use the base color; no color or an unknown color → gray. |
| `lists[{id, name, closed, pos}]` | Lists | Ordered by `pos`. `closed` → archived list. |
| `lists[].softLimit` | WIP limit | When it is a number from 1 to 10000. |
| `cards[{name, desc, idList, pos}]` | Cards | Ordered by `pos` within each list. Cards whose list is not in the file are skipped (with a warning). |
| `cards[].idShort` | Card number (#n) | Cards without one are numbered after the highest number. |
| `cards[].closed` | Card archived | |
| `cards[].idLabels` | Card labels | Unknown label ids are dropped. |
| `cards[].due` | Due date + due time | Trello stores an instant (UTC); it is converted to the user's time zone (`TimeZoneInfo.Local` in the app, or the zone passed to `Preview`). |
| `cards[].start` | Start date | Converted to a local date. |
| `cards[].dueComplete` | Complete | `dateLastActivity` is used as the completion time. |
| `cards[].cover.color` | Cover color | |
| `cards[].attachments[{name, url, bytes, mimeType, date}]` | **Link** attachments | Only `http`/`https` URLs are kept. Files uploaded to Trello are also URLs on trello.com, so they become links (they may need a Trello login to open); the files themselves are not downloaded. |
| `checklists[{name, idCard, pos, checkItems[{name, state, pos, due}]}]` | Card checklists | Ordered by the card's `idChecklists`, else `pos`. `state: "complete"` → done. Item `due` → item due date (local). |
| `customFields[{id, name, type, options}]` | Custom fields | `text` → Text, `number` → Number, `date` → Date, `checkbox` → Checkbox, `list` → Dropdown (options by `pos`). Other types → Text. |
| `cards[].customFieldItems[{idCustomField, value, idValue}]` | Custom field values | `value.text`, `value.number`, `value.date` (→ local `yyyy-MM-dd`), `value.checked` (`"true"`), `idValue` → dropdown option text. |
| `actions[{type: "commentCard", date, data: {text, card: {id}}}]` | Card comments | Oldest first, with the original date. |
| Trello ids | Created time | A Trello id encodes its creation time; cards and lists keep it as their created date. |

All imported text goes through the same sanitizer as SotoLabs imports (length caps, palette colors,
safe links, no dangling references).

## Not supported

- **Members**, card assignments (`idMembers`), watchers, votes and the activity author of comments.
  A warning is shown when the file has members.
- **Power-Ups** and `pluginData` (including Trello's own Custom Fields Power-Up settings beyond the field
  definitions above). A warning is shown when present.
- **Attachment files**: only the URL is kept as a link; nothing is downloaded. Non-http(s) attachment
  URLs are skipped with a warning.
- **Board background images**, card cover images, stickers and emoji reactions.
- **Activity history**: Trello actions other than `commentCard` (moves, edits, creation) are not turned
  into Projects activity entries.
- **Older comments**: Trello includes at most the last 1000 actions in an export, so comments older than
  that are missing (a warning is shown when the file has 1000 or more actions).
- Card **location**, **dateLastActivity** (other than for completion), subscriptions, templates
  (`isTemplate` cards are imported as normal cards), card **aging**, board **organization/workspace**,
  board **stars**, **labelNames**, permission and voting preferences.
- **Reminder** settings for due dates (`dueReminder`).
- Checklist item **assignees** (`idMember`).
- Mirror cards and linked boards (they import as plain cards with link attachments if a URL is present).
