# Deployment

Notepad is part of the SotoLabs Blazor WebAssembly app. The whole site is static files, so it can be
hosted on GitHub Pages or any static host. There is no server code and no backend.

## GitHub Pages (the default)

`.github/workflows/deploy-pages.yml` runs on every push to `main`, or manually from the Actions tab:

1. Runs the unit and component tests (`dotnet test SotoLabs.slnx -c Release`). A failing test stops
   the deployment.
2. Builds and tests the CSV Explorer front end, which is a separate app on the same site.
3. Publishes the app (`dotnet publish src/SotoLabs/SotoLabs.csproj -c Release`).
4. Sets `<base href>` to `/<repository-name>/` so the app works as a project site.
5. Copies `index.html` to `404.html` so deep links such as `/SotoLabs/notepad` load the app on refresh.
6. Adds `.nojekyll` so the `_framework` folder is served.
7. Uploads and deploys the result with the official Pages actions.

One-time setup: in the repository go to **Settings → Pages** and set **Source** to **GitHub Actions**.
The site is then at `https://<user>.github.io/<repository-name>/`, and Notepad at
`https://<user>.github.io/<repository-name>/notepad`.

## Verify a build locally, the way Pages serves it

```bash
scripts/e2e.sh
```

The script publishes Release to `artifacts/e2e-publish`, applies the same three transforms as the
workflow (base path `/SotoLabs/`, `404.html`, `.nojekyll`), and runs all browser tests against it.
`tests/e2e/server.js` behaves like GitHub Pages: it serves files under the base path, and answers
unknown paths with `404.html` and status 404.

To look at it yourself:

```bash
scripts/e2e.sh                     # or only the publish part of it
node tests/e2e/server.js artifacts/e2e-publish/wwwroot /SotoLabs/ 5300
# open http://127.0.0.1:5300/SotoLabs/notepad
```

## Other static hosts

- **Serve from a sub-path** by changing `<base href="/" />` in `index.html` to that path, with a
  trailing slash.
- **Route unknown paths to `index.html`** (a single-page-app fallback), or copy it to `404.html` as
  above.
- **MIME types:** serve `.wasm` as `application/wasm`, `.dat` and `.dll` as binary, and `.js` and
  `.mjs` as JavaScript.
- **HTTPS is required** for the File System Access API, the Clipboard API and Web Locks. Pages served
  over plain HTTP, other than `localhost`, fall back to download-based saving and lose those features.

## Requirements

| Tool | Version | Used for |
| --- | --- | --- |
| .NET SDK | 10.0 | Build, unit tests, publish |
| Node.js | 20+ | Browser tests and the test server (only for testing) |
| Playwright + Chromium | 1.63 (see `tests/e2e/package.json`) | Browser tests (only for testing) |

No runtime configuration, secrets or environment variables are needed.
