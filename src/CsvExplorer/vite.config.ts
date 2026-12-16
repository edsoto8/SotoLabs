import { defineConfig } from 'vitest/config';
import { fileURLToPath } from 'node:url';

// The app is built into the Blazor site's wwwroot so it ships with the SotoLabs
// GitHub Pages deployment at <site>/apps/csv-explorer/. `base: './'` keeps every
// asset URL relative, so it works under any base path (e.g. /SotoLabs/).
const outDir = fileURLToPath(new URL('../SotoLabs/wwwroot/apps/csv-explorer', import.meta.url));

export default defineConfig({
  base: './',
  oxc: {
    jsx: { runtime: 'automatic', importSource: 'preact' },
  },
  build: {
    outDir,
    emptyOutDir: true,
    target: 'es2022',
    sourcemap: false,
    chunkSizeWarningLimit: 700,
  },
  worker: {
    format: 'es',
  },
  optimizeDeps: {
    // SQLite-Wasm locates its .wasm file relative to its own module URL.
    exclude: ['@sqlite.org/sqlite-wasm'],
  },
  test: {
    include: ['tests/unit/**/*.test.ts'],
    environment: 'node',
  },
});
