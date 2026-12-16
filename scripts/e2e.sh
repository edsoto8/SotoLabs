#!/usr/bin/env bash
# Publishes a Release build the same way the GitHub Pages workflow does, then runs the Playwright E2E suite against it.
# Usage: scripts/e2e.sh [--no-publish] [test files...]
set -euo pipefail
cd "$(dirname "$0")/.."

OUT=artifacts/e2e-publish
if [[ "${1:-}" != "--no-publish" ]]; then
    rm -rf "$OUT"
    dotnet publish src/SotoLabs/SotoLabs.csproj -c Release -o "$OUT" --nologo
    # Same transforms as .github/workflows/deploy-pages.yml (repository name: SotoLabs).
    sed -i 's|<base href="/" />|<base href="/SotoLabs/" />|g' "$OUT/wwwroot/index.html"
    cp "$OUT/wwwroot/index.html" "$OUT/wwwroot/404.html"
    touch "$OUT/wwwroot/.nojekyll"
else
    shift
fi

if [[ $# -gt 0 ]]; then
    node --test --test-concurrency=1 "$@"
else
    node --test --test-concurrency=1 tests/e2e/*.test.js
fi
