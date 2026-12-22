# SotoLabs
Build. Experiment. Learn

A simple [Blazor WebAssembly](https://learn.microsoft.com/aspnet/core/blazor/) app (.NET 10) hosted on GitHub Pages.

## Pages

- **Home** – landing page
- **Blog** (`/blog`) – weekly notes, written as Markdown files in [`content/blog/posts`](content/blog/README.md)
  and generated into the site on every build. See the [publishing guide](docs/blog/README.md).
- **Calculator** (`/calculator`) – basic calculator with `+ − × ÷`, `%`, `±`, backspace and keyboard support
- **Notepad** (`/notepad`) – a plain-text editor modelled on Windows 11 Notepad. It has tabs; it opens
  and saves files on your device (UTF-8, UTF-16 and ANSI; CRLF, LF and CR); and it has find and replace,
  undo, zoom, light and dark themes, and session recovery. Nothing is uploaded.
  See [docs/notepad](docs/notepad/README.md).
- **File Explorer** (`/explorer`) – a keyboard-first, read-only file explorer for folders you choose
  (Chrome/Edge; folder snapshots elsewhere): tabs, dual pane, command palette, Quick Open, fuzzy and
  operator search with an optional metadata index, content search, safe previews, bookmarks.
  Nothing is uploaded and files are never modified. See [docs/explorer](docs/explorer/README.md).
- **Rocket Hop** (`/rocket-hop`) – one-button arcade game: fire the thrusters (tap, click or Space) to steer a rocket through gaps in the barriers. Your best score is saved in the browser.
- **Projects** (`/projects`) – a private, local-first project board: workspaces, boards, lists and cards
  with drag and drop, subtasks, checklists, attachments, labels, due dates, filters, search, table / calendar /
  timeline / dashboard views, templates, automation rules, recurring cards, undo/redo, import/export and
  backups. All data stays in the browser (IndexedDB). See [docs/projects](docs/projects/README.md).
- **CSV Explorer** (`/csv-explorer`) – explore, filter, profile, pivot, chart, query with SQL and transform CSV data, entirely in the browser (nothing is uploaded). It is a separate TypeScript app in [`src/CsvExplorer`](src/CsvExplorer/README.md), embedded in the page.

## Run locally

```bash
# build the CSV Explorer front end once (needs Node 22+); output goes to src/SotoLabs/wwwroot/apps/
(cd src/CsvExplorer && npm ci && npm run build)

dotnet run --project src/SotoLabs
```

To preview draft blog posts, add `-p:BlogIncludeDrafts=true` to `dotnet run` (see
[docs/blog/README.md](docs/blog/README.md)).

Without the front-end build, the CSV Explorer page shows instructions for building it instead.
See [src/CsvExplorer/README.md](src/CsvExplorer/README.md) for its tests, benchmarks and
development server.

## Tests

```bash
dotnet test SotoLabs.slnx        # unit and component tests (xUnit + bUnit) for Notepad, File Explorer, Projects and the blog
scripts/e2e.sh                   # publishes Release and runs the Notepad, File Explorer and blog browser tests (Playwright, Chromium)
cd tests/SotoLabs.Projects.E2E && npm ci && npm run publish-site && npm test   # Projects browser tests
```

The Notepad browser tests need Node.js 20+ and Playwright: run `npm install --prefix tests/e2e`, then
`npx --prefix tests/e2e playwright install chromium`. See
[docs/projects/DEPLOYMENT.md](docs/projects/DEPLOYMENT.md) for the Projects tests.

CI (`.github/workflows/ci.yml`) runs all of these, plus the CSV Explorer typecheck, unit and browser
tests, on every pull request into `main` and every push to `main`. The File Explorer browser tests run
in Google Chrome there, because Playwright's Chromium crashes on GitHub's runners (see the comment in
the workflow).

## Deploy to GitHub Pages

The workflow in `.github/workflows/deploy-pages.yml` publishes the app on every push to `main`
(or when run manually from the Actions tab). It:

- runs the .NET unit tests first; a failing test stops the deployment (so does an invalid blog post: the
  build validates every post),
- generates the blog from `content/blog/posts` during `dotnet publish`, leaving out drafts,
- builds the CSV Explorer front end (`npm ci`, `npm test`, `npm run build`) before publishing, so the
  site always ships a fresh build,
- sets `<base href>` to `/<repo-name>/` so the app works as a project site,
- copies `index.html` to `404.html` so deep links like `/calculator` work on refresh,
- adds `.nojekyll` so GitHub Pages serves the `_framework` folder.

One-time setup: in the repository go to **Settings → Pages** and set **Source** to **GitHub Actions**.
The site will then be at `https://<user>.github.io/<repo-name>/`.
