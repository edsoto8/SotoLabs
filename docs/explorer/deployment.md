# SotoExplorer — Deployment

SotoExplorer is part of the SotoLabs Blazor WebAssembly app and ships with it. It needs no extra
build step, server, configuration or secret.

## GitHub Pages (production)

The existing workflow `.github/workflows/deploy-pages.yml` deploys on every push to `main`:

1. `dotnet test SotoLabs.slnx -c Release` — includes all SotoExplorer unit and component tests; a
   failure stops the deployment.
2. Builds the CSV Explorer front end, then `dotnet publish -c Release`.
3. Rewrites `<base href>` to `/<repo-name>/`, copies `index.html` to `404.html` (so `/explorer` and
   other deep links work on refresh) and adds `.nojekyll`.

SotoExplorer's static assets (`css/explorer.css`, `js/explorer/*.js`) are ordinary files under
`wwwroot` and are published with the app. All module imports are relative to the base href, so the
page works under `/SotoLabs/` or any other project-site path.

Requirements met by GitHub Pages:

- **HTTPS** — the File System Access API only works in a secure context.
- **Static hosting** — no server code; all processing is in the browser.
- **No special headers** — SotoExplorer does not need cross-origin isolation or a custom CSP.

## Checking a build locally

```bash
scripts/e2e.sh                       # Release publish with the Pages transforms, then all browser tests
scripts/e2e.sh --no-publish tests/e2e/explorer-browse.test.js   # re-run one file against the last publish
node tests/e2e/bench/explorer-engine-bench.cjs                  # engine benchmarks (after a publish)
node tests/e2e/bench/explorer-ui-bench.js                       # UI benchmarks (after a publish)
```

`scripts/e2e.sh` publishes to `artifacts/e2e-publish` exactly as the workflow does and serves it at
`http://localhost:<port>/SotoLabs/`. The browser tests need Node.js 20+ and Playwright
(`npm install --prefix tests/e2e`, then `npx --prefix tests/e2e playwright install chromium`).

## Development server

```bash
dotnet run --project src/SotoLabs      # then open https://localhost:<port>/explorer
```

Use the HTTPS URL (or `localhost` over HTTP), because folder access requires a secure context.

## Verified

On 2026-12-16 the Release publish with the Pages transforms (base href `/SotoLabs/`, `404.html`,
`.nojekyll`) was served from a static file server and exercised by the Playwright suite in Chromium:
all 66 tests passed on two consecutive runs (22 SotoExplorer tests plus the existing pages' 44).
`/explorer` loaded directly and via the `404.html` deep-link fallback, and no console errors
appeared other than the expected 404 for the deep-link fallback. Deployment to the live GitHub Pages
site itself was not performed from this branch.
