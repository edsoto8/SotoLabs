import { defineConfig, devices } from '@playwright/test';

// Runs against the published Release build (npm run publish-site first), served like GitHub Pages
// under /SotoLabs/. Every test gets a fresh browser context, so IndexedDB starts empty.
export default defineConfig({
  testDir: './tests',
  timeout: 90_000,
  expect: { timeout: 10_000 },
  fullyParallel: true,
  workers: process.env.CI ? 2 : 4,
  reporter: [['list']],
  use: {
    baseURL: 'http://localhost:5290/SotoLabs/',
    viewport: { width: 1440, height: 900 },
    acceptDownloads: true,
    trace: 'off',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } }, grepInvert: /@mobile/ },
    { name: 'mobile', use: { ...devices['Pixel 7'] }, grep: /@mobile/ },
  ],
  webServer: {
    command: 'node scripts/serve.mjs',
    url: 'http://localhost:5290/SotoLabs/',
    reuseExistingServer: true,
    timeout: 30_000,
  },
});
