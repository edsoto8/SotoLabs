# SotoLabs
Build. Experiment. Learn

A simple [Blazor WebAssembly](https://learn.microsoft.com/aspnet/core/blazor/) app (.NET 10) hosted on GitHub Pages.

## Pages

- **Home** – landing page
- **Calculator** (`/calculator`) – basic calculator with `+ − × ÷`, `%`, `±`, backspace and keyboard support
- **Notepad** (`/notepad`) – a plain-text editor modelled on Windows 11 Notepad. It has tabs; it opens
  and saves files on your device (UTF-8, UTF-16 and ANSI; CRLF, LF and CR); and it has find and replace,
  undo, zoom, light and dark themes, and session recovery. Nothing is uploaded.
  See [docs/notepad](docs/notepad/README.md).
- **Rocket Hop** (`/rocket-hop`) – one-button arcade game: fire the thrusters (tap, click or Space) to steer a rocket through gaps in the barriers. Your best score is saved in the browser.

## Run locally

```bash
dotnet run --project src/SotoLabs
```

## Tests

```bash
dotnet test SotoLabs.slnx        # unit and component tests (xUnit + bUnit)
scripts/e2e.sh                   # publishes Release and runs the browser tests (Playwright, Chromium)
```

The browser tests need Node.js 20+ and Playwright: run `npm install --prefix tests/e2e`, then
`npx --prefix tests/e2e playwright install chromium`.

## Deploy to GitHub Pages

The workflow in `.github/workflows/deploy-pages.yml` publishes the app on every push to `main`
(or when run manually from the Actions tab). It:

- runs the unit tests first; a failing test stops the deployment,

- sets `<base href>` to `/<repo-name>/` so the app works as a project site,
- copies `index.html` to `404.html` so deep links like `/calculator` work on refresh,
- adds `.nojekyll` so GitHub Pages serves the `_framework` folder.

One-time setup: in the repository go to **Settings → Pages** and set **Source** to **GitHub Actions**.
The site will then be at `https://<user>.github.io/<repo-name>/`.
