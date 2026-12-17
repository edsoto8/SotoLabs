const { chromium } = require('playwright');
// Scrapes the in-WebAssembly engine benchmarks at /explorer/benchmark. Run after publishing:
//   node tests/e2e/bench/explorer-engine-bench.cjs [?query]
const path = require('path');
const { startServer } = require('../server.js');
const ROOT = process.env.NOTEPAD_PUBLISH_DIR ?? path.resolve(__dirname, '../../../artifacts/e2e-publish/wwwroot');
(async () => {
  const { server, url } = await startServer(ROOT, '/SotoLabs/');
  const browser = await chromium.launch();
  const page = await browser.newPage();
  page.on('pageerror', e => console.error('pageerror', e.message));
  await page.goto(url + 'explorer/benchmark' + (process.argv[2] ?? ''));
  await page.waitForSelector('[data-bench-done="true"]', { timeout: 600000 });
  const rows = await page.$$eval('[data-bench]', rs => rs.map(r => [r.dataset.bench, r.dataset.size, r.dataset.ms, r.cells[3].textContent]));
  for (const r of rows) console.log(r.join(' | '));
  await browser.close(); server.close();
})();
