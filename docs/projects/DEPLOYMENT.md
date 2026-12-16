# Projects: build, test and deploy

Projects is part of the SotoLabs site and deploys with it. Nothing extra is needed on GitHub Pages: no
server, database or secrets.

## Requirements
- .NET SDK 10
- Node.js 22+ (only for the end-to-end tests and the CSV Explorer front end)

## Run locally

```bash
dotnet run --project src/SotoLabs
# open the URL it prints and go to /projects (or click "Projects" in the menu)
```

## Tests

```bash
# core logic (xUnit) and components (bUnit), for all apps in the solution
dotnet test SotoLabs.slnx

# end-to-end (Playwright) against the published Release build, served like GitHub Pages
cd tests/SotoLabs.Projects.E2E
npm ci
npx playwright install chromium   # only if no Chromium is installed for Playwright
npm run publish-site              # dotnet publish -c Release into .site/, base href /SotoLabs/
npm test                          # functional tests (desktop + phone emulation)
npm run test:perf                 # performance test with 20 workspaces / 100 boards / 1,000 cards
```

`npm test` starts a small static server (`scripts/serve.mjs`, port 5290) that behaves like GitHub
Pages: the site lives under `/SotoLabs/`, and unknown paths get `404.html`, which is a copy of
`index.html`. That is what makes deep links like `/SotoLabs/projects/b/{id}` work after a reload.

## GitHub Pages

`.github/workflows/deploy-pages.yml` runs on every push to `main`:

1. runs `dotnet test SotoLabs.slnx -c Release` (the unit and component tests of every app, Projects
   included; a failure stops the deploy),
2. builds the CSV Explorer front end,
3. publishes `src/SotoLabs`,
4. sets `<base href>` to `/<repo-name>/`, copies `index.html` to `404.html`, adds `.nojekyll`,
5. uploads and deploys the site.

The Playwright tests are not part of the deploy workflow, because they need a browser and take a few
minutes. Run them locally before merging larger changes.

### Things that keep it working under a sub-path
- All links and navigation in Projects are relative (`projects/b/{id}`, never `/projects/...`).
- The JS module is imported with a relative path (`./_content/SotoLabs.Projects/projects.js`).
- Stylesheets are linked relatively from the Projects layout.

## Data and upgrades
- Data is stored per origin (for example `https://<user>.github.io`). All project sites on the same
  GitHub Pages domain share an origin, but Projects uses its own IndexedDB database
  (`sotolabs-projects`) and its own LocalStorage keys (`sotolabs.projects.*`), so it does not collide
  with other apps.
- When a new version changes the data schema, it migrates stored data on first load (see
  [DATA-MODEL.md](DATA-MODEL.md)). An older version of the app refuses to open data or files written by
  a newer schema instead of damaging them.
