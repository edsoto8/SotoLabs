# Projects

A private, local-first project board inside SotoLabs. You organize work in workspaces, boards, lists and
cards. Everything runs and is stored in your browser: no account, no server, no tracking.

![Board](screenshots/02-board-light.png)

| | |
|---|---|
| ![Dark theme](screenshots/09-board-dark.png) | ![Timeline](screenshots/04-view-timeline.png) |
| ![Dashboard](screenshots/04-view-dashboard.png) | ![Phone](screenshots/12-mobile-board.png) |

## Documents

| Document | What it covers |
|---|---|
| [USER-GUIDE.md](USER-GUIDE.md) | How to use the app |
| [FEATURES.md](FEATURES.md) | Feature checklist with the tests that cover each feature |
| [ARCHITECTURE.md](ARCHITECTURE.md) | Projects, state, persistence, drag and drop, security |
| [DATA-MODEL.md](DATA-MODEL.md) | Entities, storage layout, schema versions, export format |
| [TRELLO-IMPORT.md](TRELLO-IMPORT.md) | What a Trello board export import keeps and skips |
| [PERFORMANCE.md](PERFORMANCE.md) | Measurements with 20 workspaces, 100 boards and 1,000 cards |
| [BROWSER-COMPATIBILITY.md](BROWSER-COMPATIBILITY.md) | Tested browsers and the browser features used |
| [KNOWN-LIMITATIONS.md](KNOWN-LIMITATIONS.md) | What it does not do (yet) |
| [DEPLOYMENT.md](DEPLOYMENT.md) | Run, test and deploy |
| [PROGRESS.md](PROGRESS.md) | Milestones and test results |

Screenshots are in [screenshots/](screenshots/).

## Quick start

```bash
dotnet run --project src/SotoLabs      # then open /projects
dotnet test SotoLabs.slnx              # unit and component tests
```
