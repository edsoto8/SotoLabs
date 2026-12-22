# Projects: data model

The models live in `src/SotoLabs.Projects.Core/Models`. Ids are random, URL-safe strings (`Ids.New()`: the 16
bytes of a new GUID in base64url, 22 characters). Times are `DateTimeOffset`. Calendar dates (start, due) are `DateOnly`, and the
optional due time is `TimeOnly`, so a due date means the same day in every time zone.

```
Workspace 1─* Board 1─* BoardList 1─* TaskCard
                │                       ├─ Subtasks
                │                       ├─ Checklists ─* ChecklistItem
                ├─ Labels               ├─ Attachments (file → files store, or link)
                ├─ CustomFields         ├─ Comments
                ├─ Rules (automation)   ├─ CustomFieldValues (fieldId → value)
                └─ Settings             └─ Recurrence (optional)
ActivityEntry *─1 Board (and optionally a card)
BoardTemplate (built-in or custom)
```

## Entities

Workspaces, boards, lists, cards and templates are top-level records, each in its own IndexedDB object
store. Subtasks, checklists, labels, attachments, comments, custom fields and rules are nested inside their owner.
That keeps every write a single record and makes each undo step small.

### Workspace
`Id, Name, Description, Icon (emoji), Color, Position, IsArchived, ArchivedAt, CreatedAt, UpdatedAt`

### Board
`Id, WorkspaceId, Name, Description, BackgroundColor, BackgroundImageFileId?, IsFavorite, Position,
IsArchived, ArchivedAt, NextCardNumber, Labels[], CustomFields[], Rules[], Settings, CreatedAt, UpdatedAt`

- `Settings`: `DefaultView` (Kanban, Table, Calendar, Dashboard, Timeline), `ShowCardBadges`,
  `DueSoonDays` (default 2).
- `Label`: `Id, Name, Color` (a palette name: green, yellow, orange, red, purple, blue, sky, lime, pink,
  gray).
- `CustomFieldDefinition`: `Id, Name, Type` (Text, Number, Date, Checkbox, Dropdown, Url), `Options[]`
  (for Dropdown), `ShowOnCard`.
- `AutomationRule`: `Id, Enabled, Trigger, TriggerListId?, Action, ActionLabelId?, ActionListId?, Days`.
  - Triggers: CardEntersList, CardLeavesList, CardCompleted, ChecklistCompleted, CardOverdue.
  - Actions: MarkComplete, MarkIncomplete, AddLabel, RemoveLabel, SetDueInDays, MoveToList.

### BoardList
`Id, BoardId, Name, Position, IsCollapsed, WipLimit?, IsArchived, ArchivedAt, CreatedAt, UpdatedAt`

### TaskCard
`Id, BoardId, ListId, Number (#n per board), Title, Description (Markdown source), LabelIds[], Priority
(None, Low, Medium, High, Critical), StartDate?, DueDate?, DueTime?, IsComplete, CompletedAt?,
Subtasks[], Checklists[], Attachments[], Comments[], CustomFieldValues{}, CoverColor?, Position, IsArchived,
ArchivedAt, Recurrence?, RecurrenceSourceId?, OccurrenceDate?, AutomationMarks[], CreatedAt, UpdatedAt`

- `Subtask`: `Id, Title, Status` (ToDo, InProgress, Done), `Notes` (Markdown source), `DueDate?, CreatedAt,
  CompletedAt?`. Added without a schema change: older files simply have no `subtasks`.
- `Checklist`: `Id, Title, HideCompleted, Items[]`.
- `ChecklistItem`: `Id, Text, IsComplete, DueDate?, CompletedAt?`.
- `Attachment`: `Id, Kind` (File or Link), `Name, Url?, FileId?, Size, ContentType, AddedAt`. File bytes
  are in the `files` store, keyed by `FileId`.
- `Comment`: `Id, Text, CreatedAt, EditedAt?`.
- `RecurrenceRule`: `Enabled, Frequency` (Daily, Weekly, Monthly, DaysOfWeek, EveryNDays), `Interval,
  DaysOfWeek[], NextOccurrence, TargetListId?`. Generated copies carry `RecurrenceSourceId` and
  `OccurrenceDate`.
- `AutomationMarks`: ids of time-based rules that have already acted on this card, so an "overdue" rule
  acts only once.
- `BoardId` is stored on the card as well as on its list, so a board's cards can be found without
  visiting its lists.

### ActivityEntry
`Id, BoardId, CardId?, Timestamp, Action, Entity, OldValue?, NewValue?`. Activity is append-only and
indexed by `BoardId`. It is deleted with its board. `ActivityText.Describe` turns an entry into a sentence.

### BoardTemplate
`Id, Name, Description, IsBuiltIn, BackgroundColor, Lists[] (names), Labels[], CustomFields[], Rules[],
Cards[]` (each `TemplateCard` has `ListIndex, Title, Description, LabelIds, Priority, Subtasks, Checklists`; template subtasks keep only title and notes).
The six built-in templates are defined in code (`Defaults.cs`) and are never stored. Custom templates are
stored in the `templates` store.

### Settings and preferences
- `AppSettings` (IndexedDB `meta`): `MaxAttachmentBytes` (default 10 MB, 1–50 MB), `UndoDepth` (default
  50, 10–200).
- `Preferences` (LocalStorage `sotolabs.projects.preferences`): `Theme` (System, Light, Dark),
  `SidebarCollapsed`, `RecentBoardIds`, `CompactCards`.

## Storage layout (IndexedDB `sotolabs-projects`, version 1)

| Store | Key | Value |
|---|---|---|
| `workspaces`, `boards`, `lists`, `cards`, `templates` | `id` | `{ id, rev, data }`: `data` is the entity JSON (camelCase), `rev` a revision counter |
| `activity` | `id` | an activity entry, index `boardId` |
| `files` | `id` | `{ id, name, type, size, addedAt, blob }` |
| `meta` | `key` | `schema` (the schema version) and `settings` |

## Schema versions and migrations

`DataMigrator.CurrentVersion` is **1**. The stored data and every export carry a schema version. On load
and on import, `DataMigrator` runs the migration steps from the stored version up to the current one, in
order, on the raw JSON. It refuses data from a newer version, with a clear message, instead of guessing.
To change the schema, add a `MigrationStep(n, MigrateVnToVn+1)` and bump `CurrentVersion`.
`MigrationTests` covers the pipeline. The IndexedDB version (the object-store layout) is versioned
separately in `projects.js`.

## Export file format

```json
{
  "format": "sotolabs-projects",
  "schemaVersion": 1,
  "exportedAt": "2026-12-16T21:53:00+00:00",
  "scope": "all | workspace | board",
  "workspaces": [], "boards": [], "lists": [], "cards": [], "activity": [],
  "templates": [], "settings": {},
  "files": [ { "id": "…", "name": "…", "type": "…", "size": 0, "addedAt": "…", "base64": "…" } ]
}
```

`files` is present only in a full backup "with attachments". Archived records are included, because an
export is a backup. Imports never reuse ids: everything imported as a copy gets new ids, and references
(list → board, card → list, label ids, rule list ids, recurrence target lists) are remapped.

Imports are limited as follows (`ImportLimits`):

| Field | Maximum length |
|---|---|
| Names | 500 |
| Descriptions and comments | 50,000 |
| URLs | 4,096 |
| Custom field values | 5,000 |

The JSON file itself can be at most 256 MB of text.
