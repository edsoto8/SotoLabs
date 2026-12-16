# SotoLabs
Build. Experiment. Learn

A simple [Blazor WebAssembly](https://learn.microsoft.com/aspnet/core/blazor/) app (.NET 10) hosted on GitHub Pages.

## Pages

- **Home** – landing page
- **Calculator** (`/calculator`) – basic calculator with `+ − × ÷`, `%`, `±`, backspace and keyboard support
- **Rocket Hop** (`/rocket-hop`) – one-button arcade game: fire the thrusters (tap, click or Space) to steer a rocket through gaps in the barriers. Your best score is saved in the browser.
- **Projects** (`/projects`) – a private, local-first project board: workspaces, boards, lists and cards
  with drag and drop, checklists, attachments, labels, due dates, filters, search, table / calendar /
  timeline / dashboard views, templates, automation rules, recurring cards, undo/redo, import/export and
  backups. All data stays in the browser (IndexedDB). See [docs/projects](docs/projects/README.md).
- **CSV Explorer** (`/csv-explorer`) – explore, filter, profile, pivot, chart, query with SQL and transform CSV data, entirely in the browser (nothing is uploaded). It is a separate TypeScript app in [`src/CsvExplorer`](src/CsvExplorer/README.md), embedded in the page.

## Run locally

```bash
# build the CSV Explorer front end once (needs Node 22+); output goes to src/SotoLabs/wwwroot/apps/
(cd src/CsvExplorer && npm ci && npm run build)

dotnet run --project src/SotoLabs
```

Without the front-end build, the CSV Explorer page shows instructions for building it instead.
See [src/CsvExplorer/README.md](src/CsvExplorer/README.md) for its tests, benchmarks and
development server.

## Tests

```bash
dotnet test SotoLabs.slnx                 # Projects: xUnit core tests and bUnit component tests
cd tests/SotoLabs.Projects.E2E && npm ci && npm run publish-site && npm test   # Playwright end-to-end
```

See [docs/projects/DEPLOYMENT.md](docs/projects/DEPLOYMENT.md) for details.

## Deploy to GitHub Pages

The workflow in `.github/workflows/deploy-pages.yml` publishes the app on every push to `main`
(or when run manually from the Actions tab). It:

- sets `<base href>` to `/<repo-name>/` so the app works as a project site,
- copies `index.html` to `404.html` so deep links like `/calculator` work on refresh,
- adds `.nojekyll` so GitHub Pages serves the `_framework` folder.
- builds the CSV Explorer front end (`npm ci`, `npm test`, `npm run build`) before publishing, so the
  site always ships a fresh build,
- runs the .NET tests (`dotnet test SotoLabs.slnx -c Release`); a failing test stops the deploy.

One-time setup: in the repository go to **Settings → Pages** and set **Source** to **GitHub Actions**.
The site will then be at `https://<user>.github.io/<repo-name>/`.
