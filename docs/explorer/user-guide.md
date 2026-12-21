# File Explorer — User guide

File Explorer (`/explorer` in SotoLabs) is a keyboard-first file explorer for folders on your own
computer. It runs entirely in your browser. It is **read-only**: it can browse, search, preview,
download a copy and copy names or paths, but it cannot change, move, rename or delete anything.

![File Explorer in the light theme](screenshots/overview-light.png)

## 1. Add a folder

Press `Ctrl+O` (`⌘O`) or click **Add folder…** and choose a folder. The browser asks you to allow
**view** access; File Explorer never asks for edit access. The folder appears under **Locations** in
the sidebar. Add as many folders as you like.

- **Drag and drop** a folder onto the window to add it (Chrome/Edge).
- **Browsers without folder access** (Firefox, Safari): use **Add a folder snapshot…** It reads the
  folder's file list once. A snapshot is clearly labelled "Snapshot — not live" and does not update.
- New folders are **indexed** (names, sizes, dates only) so that Quick Open and search can find any
  file quickly. Turn this off in Settings → Search.

After a page reload, the browser forgets permission. Locations show **Reconnect**: click it (or
press `Enter` on it) and confirm the browser's prompt. **Reconnect all** is in Manage locations
(`Ctrl+Shift+M`). If a folder was moved or deleted, choose **Relocate** to pick it again; bookmarks
and history that point into it keep working once it is relocated.

Paths are shown relative to the location's name (for example `my-project/src/app.cs`). Your
computer's full paths are never shown or stored — the browser does not reveal them.

## 2. Move around

| To | Press |
| --- | --- |
| Move the selection | `↑` `↓`, `Home` `End`, `PgUp` `PgDn` |
| Open a folder or preview a file | `Enter` |
| Go to the parent folder | `Backspace` or `Alt+↑` |
| Back / forward | `Alt+←` / `Alt+→` |
| Jump to a name | Type its first letters |
| Type an address | `Ctrl+L`, then a path such as `my-project/src` (autocompletes with `Tab`) |
| Switch focus between sidebar, list and preview | `F6` / `Shift+F6` |

The sidebar tree follows the folder you are in. Every tab keeps its own back/forward history, and
returning to a folder restores its scroll position and selection.

## 3. Commands and Quick Open

- **Command palette** — `Ctrl+K` (or `Ctrl+Shift+P`). Type a few letters of any command: `tog pre`
  finds "Toggle preview pane". Recently used commands are listed first. Start with `@` to list
  bookmarks.
- **Quick Open** — `Ctrl+P`. Fuzzy-find any file or folder by name across your locations; `Enter`
  shows it in its folder.

## 4. Select, copy and download

- `Shift+↑/↓` extends the selection, `Ctrl+Click` toggles an item, `Ctrl+A` selects all, and
  "Invert selection" is in the palette.
- `Ctrl+C` copies the selected **names** as text; `Ctrl+Shift+C` copies their relative **paths**.
- `Ctrl+S` downloads a **copy** of the selected file. The original is not touched.
- `Alt+N` opens a **copy** of a text file in SotoLabs Notepad. Notepad cannot write back to the
  original.
- `F2` (or `Alt+Enter`) shows **Properties**: name, kind, size, last modified, location and (for
  folders) what they contain. Fields the browser does not provide (created date, owner, permissions,
  attributes) are not shown as if they were known.

## 5. Preview

- `Space` opens **Quick Look** for the selected file: text and code (with light syntax colouring and
  find with `Ctrl+F`), Markdown as source, CSV/TSV as a table, images, PDFs (in the browser's viewer),
  audio and video (never autoplayed). `↑`/`↓` move to the next file while it stays open; `Esc` closes.
- `Shift+Space` (or `Alt+P`) toggles the **preview pane** on the right, which follows the selection.
- HTML, SVG and scripts are always shown as **text**, never rendered or run.
- Large files are previewed up to 2 MB (Settings → Preview); the rest is not read.

## 6. Search

Press `Ctrl+F` to search the current folder and its subfolders, `Ctrl+Shift+F` to search all
locations, or `Ctrl+Alt+F` to filter the current folder as you type. Use operators such as
`ext:cs`, `size:>10MB`, `modified:last7days`, `type:image`, `-path:node_modules`. Turn on
**Contents** (`Ctrl+Shift+H`) to search inside text files. See the [search syntax](search-syntax.md).

The results banner always says whether the search was **complete** and **what was searched**;
disconnected locations are listed as not searched.

## 7. Views, tabs and panes

- Views: **Details** (`Ctrl+Alt+1`), **List** (`Ctrl+Alt+2`), **Grid** with thumbnails (`Ctrl+Alt+3`),
  **Columns** (`Ctrl+Alt+4`).
- Sort by clicking a column header or with the palette ("Sort by…"). Folders are listed first
  (Settings → Navigation) and names sort naturally (`file2` before `file10`).
- Show, hide, resize and reorder columns in Settings → Columns (resize also by dragging the header
  edge).
- **Dual pane**: `Ctrl+\`. `Tab` switches panes.
- **Tabs**: new `Alt+T` (or `Ctrl+T` in full screen), close `Alt+W`, next `Alt+PageDown`, reopen closed
  `Alt+Shift+T`, open the selected folder in a new tab with `Ctrl+Enter`; middle-click a tab to close it. Tabs are restored after a
  reload.
- Resize the sidebar and preview pane by dragging their edges. `F11` toggles full screen.

## 8. Bookmarks and smart locations

- `Ctrl+D` bookmarks the current folder; `Ctrl+Shift+D` bookmarks the selected item.
- **Manage bookmarks** (`Ctrl+Shift+O`): rename, group (category), pin, reorder (`Alt+↑/↓`), choose a
  startup folder, remove. Removing a bookmark never deletes anything on disk.
- Pinned bookmarks open with `Alt+1`…`Alt+9` (`Ctrl+1`…`Ctrl+9` on macOS).
- **Save search** stores the current search as a bookmark.
- **Smart locations** in the sidebar are ready-made searches: recently modified, large files, recent
  source code, PDFs, C#, SQL, Markdown and images.

## 9. Tools

- **Analyze this folder** (`Alt+Shift+A`): total size, largest files and folders, file types, and
  groups of files that share a name. Same-name groups are **not** confirmed duplicates — contents are
  not compared.
- **File types in this folder**, **Largest files here**, **Recently modified here**.
- The status bar names project types it recognizes from file names (for example a .NET solution or a
  Node.js package).

## 10. Settings and your data

Open Settings with `Ctrl+,`. Theme (light, dark, system), density, font size, default view, hidden
files, folders first, single- or double-click to open, Vim keys, every keyboard shortcut, search and
index options, preview limits.

**Settings → Privacy and data** shows what is stored in this browser and lets you clear indexes,
bookmarks, history or everything. Removing a location offers to delete its index and history too.
See [security and privacy](security-privacy.md).

## Getting help

`?` or `F1` opens Help: searchable shortcuts, search syntax, privacy and a live **browser
compatibility** check for the browser you are using.
