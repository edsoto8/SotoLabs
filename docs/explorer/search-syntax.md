# File Explorer — Search syntax

Search matches **names** of files and folders. Turn on **Contents** to also search inside text files.
The same reference is in the app under **Help → Search syntax** (the ⓘ button next to the search box).

## Where to search

| Scope | Shortcut | What it covers |
| --- | --- | --- |
| Filter folder | `Ctrl+Alt+F` (Vim: `/`) | Narrows the current folder's list as you type. Nothing else is read. |
| Subfolders | `Ctrl+F` | The current folder and everything below it. |
| Everywhere | `Ctrl+Shift+F` | Every mounted location that is connected. |

Change the scope with the selector next to the search box. `Enter` runs the search, `Esc` cancels a
running search or clears the box, `↓` moves into the results.

## Words and operators

All terms must match (AND). Terms are case-insensitive.

| Syntax | Meaning | Example |
| --- | --- | --- |
| `word` | Name contains the word. Fuzzy (letters in order) unless fuzzy matching is off in Settings → Search. | `invoice 2024` |
| `"exact phrase"` | Name contains the exact text, including spaces. | `"final report"` |
| `-word` | Name must not contain the word. | `report -draft` |
| `ext:` | Extension, without the dot. Comma means "or". `-ext:` excludes. | `ext:cs,razor` · `-ext:min.js` |
| `name:` | Whole-name pattern with `*` and `?`. | `name:*Tests.cs` |
| `path:` | Relative path (from the location's root) contains the text. `-path:` excludes. | `path:src/` · `-path:node_modules` |
| `type:` | `folder`, `file`, `code`, `text`, `markup`, `data`, `config`, `image`, `pdf`, `audio`, `video`, `archive`, `document`, `spreadsheet`, `presentation`, `font`. `-type:` excludes. | `type:image` · `-type:folder` |
| `size:` | `>`, `<`, `>=`, `<=`, exact, a range `a..b`, or `empty`. Units `B`, `KB`, `MB`, `GB`, `TB` (1 KB = 1024 bytes). | `size:>10MB` · `size:1MB..5MB` · `size:empty` |
| `modified:` | `today`, `yesterday`, `thisweek`, `lastweek`, `thismonth`, `thisyear`, `lastNdays`, `lastNhours`, a date (`2024`, `2024-06`, `2024-06-01`), a comparison (`>2024-06-01`) or a range (`2024-01..2024-03`). Dates are local time. | `modified:last7days` · `modified:>2024-06-01` |

`size:` and `modified:` cannot be negated. An invalid operator value is reported under the search
box instead of being silently ignored.

Examples:

- `ext:cs -path:obj -path:bin Service` — C# files with "Service" in the name, outside build folders.
- `type:image size:>5MB modified:thisyear` — large images changed this year.
- `name:README* -path:node_modules` — READMEs that are not in dependencies.

## Content search

Turn on **Contents** (`Ctrl+Shift+H`) and the remaining words become the text to look for inside
files. Operators still choose which files are read: `ext:cs,razor TODO` reads only `.cs` and
`.razor` files and looks for "TODO".

- Options (Settings → Search): match case, whole word, regular expression.
- Regular expressions run on .NET's linear-time engine, so patterns like `(a+)+$` cannot hang the
  page. Patterns that engine does not support (backreferences, lookarounds) fall back to the normal
  engine with a 200 ms limit per file; a file that hits the limit is reported as incomplete.
- Limits (Settings → Search): files larger than 1 MB (default) and files that look binary are
  skipped; at most 5,000 files (default) are read per search; at most 50 matches are kept per file.
- Results show matching lines with the match highlighted. Nothing read is stored: contents are
  discarded when the search ends.

## Completeness and indexes

Each result list says whether the search was **complete** or **partial**, and **What was searched**
lists every location and how it was covered:

- **Index** — the location has a metadata index (names, sizes, dates). Fast, but only as current as
  the index; the index's age is shown and stale indexes are flagged.
- **Live** — the folders were read now.
- **Skipped** — the location is disconnected or needs permission. Its files were **not** searched,
  and the results say so.

Folders excluded from indexing (default: `.git`, `node_modules`, `bin`, `obj`, `.vs`, `dist`,
`build`; edit in Settings → Search) and folders that could not be read make a search partial and are
listed. Results are capped at 5,000 by default; reaching the cap also makes a search partial.

## Quick Open (`Ctrl+P`)

Quick Open is a fuzzy finder for files and folders by name. It ranks, in order of boost: bookmarks,
recent and frequently opened items, entries of folders read this session, and every entry of each
location's index. Without an index it can only find what you have already browsed this session —
the footer says which. New locations are indexed when they are added (Settings → Search, "Index a
folder when it is added"), so Quick Open normally covers everything. Start with `@` to list bookmarks or `>` to switch to commands.

## Saved searches and smart locations

- **Save search** in the results banner stores the query, scope and sort as a bookmark; open it
  like any bookmark.
- The sidebar's **Smart locations** are built-in saved searches (recently modified, large files,
  images, documents, code, archives…). They run on indexes when available.
