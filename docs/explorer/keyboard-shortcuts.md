# File Explorer — Keyboard shortcuts

Every action in File Explorer is a command. Each command can be run from the command palette
(`Ctrl+K`, `⌘K` on macOS), and most have a default shortcut. All shortcuts can be changed in
**Settings → Keyboard shortcuts**, which shows conflicts and warns about keys the browser keeps for
itself. The same table, with a search box, is in the app under **Help** (`?` or `F1`).

The tables below were generated from the running app's own Help dialog (Windows/Linux, and macOS by
emulating a Mac platform), so they match the defaults that ship.

## How the keyboard works

- **Context-aware.** A shortcut applies where it makes sense: "File list" keys only act when the file
  list has focus, "Sidebar" keys in the sidebar, "Quick Look" keys while Quick Look is open, and so
  on. "Anywhere" keys work everywhere except inside dialogs.
- **Typing is never hijacked.** In a text field (search box, address bar, palette, dialogs) only
  shortcuts that make sense there run (command palette, Quick Open, search, `F6`). Letters, `?`, `/`
  and Vim keys type normally.
- **Type-ahead.** Typing letters in the file list or sidebar jumps to the next matching name.
- **Focus regions.** `F6` / `Shift+F6` cycle toolbar → sidebar → file list(s) → preview. `Tab` switches
  between panes in dual-pane mode.
- **Browser-reserved keys.** Browsers keep `Ctrl+T`, `Ctrl+W`, `Ctrl+N`, `Ctrl+Tab` (`⌘T`, `⌘W`, `⌘N`,
  `⌘Q` on macOS). File Explorer lists them but also binds `Alt` alternatives (`Alt+T`, `Alt+W`,
  `Alt+PageDown`…). In full screen (`F11`) it asks for keyboard lock where supported, so the
  `Ctrl` versions can reach it.
- **Vim mode** (off by default; Settings → Navigation or the palette command "Toggle Vim keys") adds
  `j`/`k` (down/up), `h`/`l` (parent/open), `gg`/`G` (first/last), `/` (filter), `f` (Quick Open),
  `b` (go to bookmark), `gh` (all locations) and the other keys shown in the last column. Vim keys never fire while typing in a text field. A
  "VIM" badge appears in the status bar when it is on.
- **Sequences** such as `g` then `g` are typed one key after the other.

## Default shortcuts

### Navigation

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Go back | Anywhere | `Alt+←` `Ctrl+[` | `⌥←` `⌘[` |  |
| Go forward | Anywhere | `Alt+→` `Ctrl+]` | `⌥→` `⌘]` |  |
| Go to parent folder | Anywhere | `Alt+↑` | `⌥↑` `⌘↑` |  |
| Refresh | Anywhere | `F5` `Alt+R` | `F5` `⌥R` |  |
| Edit address | Anywhere | `Ctrl+L` `Alt+D` | `⌘L` `⌥D` |  |
| Go to all locations | Anywhere | `Alt+Home` | `⌥Home` |  |
| Parent folder | File list | `Backspace` | `⌫` | `H` |
| Focus next region | Anywhere | `F6` | `F6` |  |
| Focus previous region | Anywhere | `Shift+F6` | `⇧F6` |  |
| Focus sidebar | Anywhere | `Ctrl+Shift+E` | `⇧⌘E` |  |
| Focus file list | Anywhere | `Ctrl+Shift+L` | `⇧⌘L` |  |

### General

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Show all commands | Anywhere | `Ctrl+K` `Ctrl+Shift+P` | `⌘K` `⇧⌘P` |  |
| Quick Open file or folder | Anywhere | `Ctrl+P` `Ctrl+E` | `⌘P` `⌘E` |  |
| Settings | Anywhere | `Ctrl+,` | `⌘,` |  |
| Customize keyboard shortcuts | Anywhere | — | — |  |
| Toggle Vim keys | Anywhere | — | — |  |

### Bookmarks

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Go to bookmark | Anywhere | `Ctrl+Shift+B` | `⇧⌘B` |  |
| Bookmark this folder | Anywhere | `Ctrl+D` | `⌘D` |  |
| Bookmark selected item | Anywhere | `Ctrl+Shift+D` | `⇧⌘D` |  |
| Manage bookmarks… | Anywhere | `Ctrl+Shift+O` | `⇧⌘O` |  |
| Open pinned favorite 1 | Anywhere | `Alt+1` | `⌃1` |  |
| Open pinned favorite 2 | Anywhere | `Alt+2` | `⌃2` |  |
| Open pinned favorite 3 | Anywhere | `Alt+3` | `⌃3` |  |
| Open pinned favorite 4 | Anywhere | `Alt+4` | `⌃4` |  |
| Open pinned favorite 5 | Anywhere | `Alt+5` | `⌃5` |  |
| Open pinned favorite 6 | Anywhere | `Alt+6` | `⌃6` |  |
| Open pinned favorite 7 | Anywhere | `Alt+7` | `⌃7` |  |
| Open pinned favorite 8 | Anywhere | `Alt+8` | `⌃8` |  |
| Open pinned favorite 9 | Anywhere | `Alt+9` | `⌃9` |  |

### Search

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Search this folder and subfolders | Anywhere | `Ctrl+F` | `⌘F` |  |
| Search all locations | Anywhere | `Ctrl+Shift+F` | `⇧⌘F` |  |
| Filter current folder | Anywhere | `Ctrl+Alt+F` | `⌥⌘F` | `/` |
| Search file contents | Anywhere | `Ctrl+Shift+H` | `⇧⌘H` |  |
| Cancel search | Anywhere | — | — |  |
| Save this search… | Anywhere | — | — |  |
| Build search index for this location | Anywhere | — | — |  |
| Cancel indexing | Anywhere | — | — |  |

### Help

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Search syntax reference | Anywhere | — | — |  |
| Keyboard shortcuts and help | Anywhere | `?` `F1` `Ctrl+/` | `?` `F1` `⌘/` |  |
| Browser compatibility status | Anywhere | — | — |  |
| About File Explorer (read-only) | Anywhere | — | — |  |

### View

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Toggle preview pane | Anywhere | `Shift+Space` `Alt+P` | `⇧Space` `⌥P` |  |
| Toggle sidebar | Anywhere | `Ctrl+B` | `⌘B` |  |
| Details view | Anywhere | `Ctrl+Alt+1` | `⌥⌘1` |  |
| List view | Anywhere | `Ctrl+Alt+2` | `⌥⌘2` |  |
| Grid view | Anywhere | `Ctrl+Alt+3` | `⌥⌘3` |  |
| Column view | Anywhere | `Ctrl+Alt+4` | `⌥⌘4` |  |
| Toggle dual pane | Anywhere | `Ctrl+\` `Alt+Shift+D` | `⌘\` `⌥⇧D` |  |
| Switch to other pane | File list | `Tab` `Shift+Tab` | `Tab` `⇧Tab` |  |
| Toggle full screen | Anywhere | `F11` `Alt+Shift+F` | `F11` `⌥⇧F` |  |
| Toggle hidden files | Anywhere | `Alt+H` | `⌥H` |  |
| Cycle theme (system, light, dark) | Anywhere | — | — |  |
| Toggle compact / comfortable rows | Anywhere | — | — |  |
| Toggle folders first | Anywhere | — | — |  |
| Sort by name | Anywhere | — | — |  |
| Sort by date modified | Anywhere | — | — |  |
| Sort by size | Anywhere | — | — |  |
| Sort by type | Anywhere | — | — |  |
| Choose columns… | Anywhere | — | — |  |

### Tabs

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| New tab | Anywhere | `Ctrl+T` `Alt+T` | `⌘T` `⌥T` |  |
| Close tab | Anywhere | `Ctrl+W` `Alt+W` | `⌘W` `⌥W` |  |
| Next tab | Anywhere | `Ctrl+Tab` `Alt+PgDn` | `⌃Tab` `⌥Page Down` |  |
| Previous tab | Anywhere | `Ctrl+Shift+Tab` `Alt+PgUp` | `⌃⇧Tab` `⌥Page Up` |  |
| Reopen closed tab | Anywhere | `Ctrl+Shift+T` `Alt+Shift+T` | `⇧⌘T` `⌥⇧T` |  |
| Duplicate tab | Anywhere | — | — |  |
| Close other tabs | Anywhere | — | — |  |
| Close all tabs | Anywhere | — | — |  |
| Move tab left | Anywhere | `Alt+Shift+PgUp` | `⌥⇧Page Up` |  |
| Move tab right | Anywhere | `Alt+Shift+PgDn` | `⌥⇧Page Down` |  |

### Locations

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Add folder (read-only)… | Anywhere | `Ctrl+O` | `⌘O` |  |
| Add folder snapshot (fallback)… | Anywhere | — | — |  |
| Manage locations and indexes… | Anywhere | `Ctrl+Shift+M` | `⇧⌘M` |  |
| Reconnect this location | Anywhere | — | — |  |
| Reconnect all locations | Anywhere | — | — |  |

### Tools

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Analyze this folder… | Anywhere | `Alt+Shift+A` | `⌥⇧A` |  |
| Largest files here | Anywhere | — | — |  |
| Recently modified here | Anywhere | — | — |  |
| Recently modified source code here | Anywhere | — | — |  |
| File types in this folder | Anywhere | — | — |  |

### File

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Quick Look | File list | `Space` | `Space` |  |
| Properties | File list | `F2` `Alt+Enter` | `F2` `⌥↩` |  |
| Download a copy | Anywhere | `Ctrl+S` | `⌘S` |  |
| Open a copy in Notepad | Anywhere | `Alt+N` | `⌥N` |  |
| Show in folder | Anywhere | `Ctrl+Shift+R` | `⇧⌘R` |  |
| Open | File list | `Enter` | `↩` | `L` |
| Open in new tab | File list | `Ctrl+Enter` | `⌘↩` |  |
| Show actions for item | File list | `Shift+F10` `Menu` | `⇧F10` `Menu` |  |

### Clipboard

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Copy name | File list | `Ctrl+C` | `⌘C` |  |
| Copy relative path | File list | `Ctrl+Shift+C` | `⇧⌘C` |  |
| Copy name without extension | Anywhere | — | — |  |
| Copy path inside location | Anywhere | — | — |  |
| Copy current folder path | Anywhere | — | — |  |

### Selection

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Next item | File list | `↓` | `↓` | `J` |
| Previous item | File list | `↑` | `↑` | `K` |
| Extend selection down | File list | `Shift+↓` | `⇧↓` |  |
| Extend selection up | File list | `Shift+↑` | `⇧↑` |  |
| Left / parent folder | File list | `←` | `←` |  |
| Right / open folder | File list | `→` | `→` |  |
| Extend selection left | File list | `Shift+←` | `⇧←` |  |
| Extend selection right | File list | `Shift+→` | `⇧→` |  |
| First item | File list | `Home` | `Home` | `G then G` |
| Last item | File list | `End` | `End` | `Shift+G` |
| Select to first item | File list | `Shift+Home` | `⇧Home` |  |
| Select to last item | File list | `Shift+End` | `⇧End` |  |
| Page down | File list | `PgDn` | `Page Down` |  |
| Page up | File list | `PgUp` | `Page Up` |  |
| Select page down | File list | `Shift+PgDn` | `⇧Page Down` |  |
| Select page up | File list | `Shift+PgUp` | `⇧Page Up` |  |
| Toggle selection of item | File list | `Ctrl+Space` `Insert` | `⌘Space` `Insert` |  |
| Select all | File list | `Ctrl+A` | `⌘A` |  |
| Invert selection | Anywhere | — | — |  |
| Clear filter or selection | File list | `Esc` | `Esc` |  |

### Sidebar

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Next | Sidebar | `↓` | `↓` | `J` |
| Previous | Sidebar | `↑` | `↑` | `K` |
| First | Sidebar | `Home` | `Home` |  |
| Last | Sidebar | `End` | `End` |  |
| Expand | Sidebar | `→` | `→` | `L` |
| Collapse | Sidebar | `←` | `←` | `H` |
| Open | Sidebar | `Enter` `Space` | `↩` `Space` |  |
| Open in new tab | Sidebar | `Ctrl+Enter` | `⌘↩` |  |
| Edit bookmark | Sidebar | `F2` | `F2` |  |
| Remove bookmark | Sidebar | `Del` | `⌦` |  |
| Move bookmark up | Sidebar | `Alt+↑` | `⌥↑` |  |
| Move bookmark down | Sidebar | `Alt+↓` | `⌥↓` |  |
| Actions | Sidebar | `Shift+F10` `Menu` | `⇧F10` `Menu` |  |
| Back to file list | Sidebar | `Esc` | `Esc` |  |

### Quick Look

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Close Quick Look | Quick Look | `Esc` `Space` | `Esc` `Space` |  |
| Next file | Quick Look | `↓` `→` | `↓` `→` | `J` |
| Previous file | Quick Look | `↑` `←` | `↑` `←` | `K` |
| Find in file | Quick Look | `Ctrl+F` | `⌘F` |  |
| Copy text | Quick Look | `Ctrl+C` | `⌘C` |  |
| Zoom in | Quick Look | `=` `+` `Ctrl+=` | `=` `+` `⌘=` |  |
| Zoom out | Quick Look | `-` `Ctrl+-` | `-` `⌘-` |  |
| Show in folder | Quick Look | `Enter` | `↩` |  |
| Properties | Quick Look | `F2` `Alt+Enter` | `F2` `⌥↩` |  |
| Open a copy in Notepad | Quick Look | `Alt+N` | `⌥N` |  |

### Preview

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Find in preview | Preview pane | `Ctrl+F` | `⌘F` |  |
| Copy preview text | Preview pane | `Ctrl+C` | `⌘C` |  |
| Zoom in | Preview pane | `=` `+` | `=` `+` |  |
| Zoom out | Preview pane | `-` | `-` |  |
| Back to file list | Preview pane | `Esc` | `Esc` |  |

### Privacy

| Command | Where | Windows / Linux | macOS | Vim mode |
| --- | --- | --- | --- | --- |
| Clear recent history | Anywhere | — | — |  |
| Privacy and stored data… | Anywhere | — | — |  |

## Notes on the spec's requested keys

| Request | How it is handled |
| --- | --- |
| `F2` (rename in most explorers) | Opens **Properties**. Renaming is not available: version 1 is read-only. |
| `Ctrl+C` / `Ctrl+Shift+C` | Copy the selected names / relative paths as text. Files themselves are not copied. |
| `Ctrl+T`, `Ctrl+W`, `Ctrl+Tab` | Reserved by browsers outside full screen; `Alt+T`, `Alt+W`, `Alt+PageDown` work everywhere. |
| `Ctrl+Shift+F` | Search all locations. (`Ctrl+F` searches the current folder and subfolders.) |
| `?` | Help. `F1` and `Ctrl+/` also work, including on keyboards where `?` needs Shift. |
