/**
 * Browser benchmark: measures the real UI in headless Chromium against the
 * production build (`npm run build`, then `npm run bench:browser`).
 * For each size it uploads a generated CSV and times: import until the grid
 * shows the rows, a global search, a column sort, and the first SQL query
 * (which includes loading the data into SQLite).
 */
const { chromium } = require('playwright');
const { spawn } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');

const SIZES = (process.argv[2] || '100,1000,10000,100000,500000').split(',').map(Number);
const PORT = 4173;

function generateCsv(rows) {
  let seed = 42;
  const rand = () => ((seed = (seed * 1664525 + 1013904223) >>> 0) / 2 ** 32);
  const pick = list => list[Math.floor(rand() * list.length)];
  const customer = () => {
    const name = `Customer ${Math.floor(rand() * 500)}`;
    customers.add(name);
    return name;
  };
  const regions = ['North', 'South', 'East', 'West', 'Central'];
  const products = ['Laptop', 'Monitor', 'Desk', 'Chair', 'Pens', 'Paper', 'Jacket', 'Hoodie'];
  const customers = new Set();
  const lines = ['OrderID,OrderDate,Region,Product,Customer,Quantity,UnitPrice,Discount,Amount,Shipped,Rating,Notes'];
  for (let i = 0; i < rows; i++) {
    const q = 1 + Math.floor(rand() * 20);
    const p = +(5 + rand() * 1200).toFixed(2);
    const d = pick([0, 0, 0.05, 0.1]);
    const day = new Date(Date.UTC(2024, 0, 1) + Math.floor(rand() * 730) * 864e5).toISOString().slice(0, 10);
    lines.push(
      [`SO-${100000 + i}`, day, pick(regions), pick(products), customer(), q, p, d, (q * p * (1 - d)).toFixed(2),
        rand() < 0.7 ? 'Yes' : 'No', rand() < 0.1 ? '' : 1 + Math.floor(rand() * 5), rand() < 0.2 ? '"Note, with comma"' : ''].join(','),
    );
  }
  const collator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });
  const firstCustomer = [...customers].sort(collator.compare)[0];
  return { text: lines.join('\n'), firstCustomer };
}

async function waitForServer(url, attempts = 100) {
  for (let i = 0; i < attempts; i++) {
    const ok = await new Promise(resolve =>
      require('node:http')
        .get(url, res => {
          res.resume();
          resolve(res.statusCode === 200);
        })
        .on('error', () => resolve(false)),
    );
    if (ok) return true;
    await new Promise(r => setTimeout(r, 200));
  }
  return false;
}

(async () => {
  const base = `http://localhost:${PORT}/`;
  // Reuse a running `vite preview` (e.g. from the e2e tests); otherwise start one.
  const server = (await waitForServer(base, 1))
    ? null
    : spawn('npx', ['vite', 'preview', '--port', String(PORT), '--strictPort'], { cwd: path.join(__dirname, '..'), stdio: 'ignore' });
  const results = [];
  try {
    if (!(await waitForServer(base))) throw new Error('vite preview did not start; run `npm run build` first');
    const browser = await chromium.launch();
    for (const n of SIZES) {
      const file = path.join(os.tmpdir(), `csv-explorer-bench-${n}.csv`);
      const { text, firstCustomer } = generateCsv(n);
      fs.writeFileSync(file, text);
      const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
      await page.goto(base);
      const fmt = n.toLocaleString('en-US');
      const count = page.getByTestId('row-count');

      let t0 = Date.now();
      await page.getByTestId('file-input').setInputFiles(file);
      await page.waitForFunction(f => document.querySelector('[data-testid=row-count]')?.textContent?.includes(`${f} of ${f} rows`), fmt, { timeout: 600_000 });
      const importMs = Date.now() - t0;

      t0 = Date.now();
      await page.getByLabel('Search the data').fill('north');
      await page.waitForFunction(f => !document.querySelector('[data-testid=row-count]')?.textContent?.startsWith(`${f} of`), fmt, { timeout: 120_000 });
      const searchMs = Date.now() - t0 - 200; // minus the 200 ms typing debounce
      await page.getByLabel('Search the data').fill('');
      await count.filter({ hasText: `${fmt} of ${fmt} rows` }).waitFor();

      t0 = Date.now();
      await page.locator('.ghead', { hasText: 'Customer' }).locator('.title').click();
      // Done when the first visible row holds the smallest customer name.
      await page.waitForFunction(
        first => document.querySelector('.grid-body .grid-row')?.querySelectorAll('.gcell:not(.rownum)')[4]?.textContent === first,
        firstCustomer,
        { timeout: 120_000 },
      );
      const sortMs = Date.now() - t0;

      const heapMB = await page.evaluate(() => (performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1e6) : null));

      await page.getByRole('tab', { name: 'SQL Workspace' }).click();
      await page.locator('.sql-editor .cm-content').click();
      t0 = Date.now();
      await page.keyboard.press('Control+Enter');
      await page.locator('.sql-toolbar', { hasText: '100 rows' }).waitFor({ timeout: 600_000 });
      const sqlMs = Date.now() - t0;

      results.push({ rows: n, sizeMB: +(fs.statSync(file).size / 1e6).toFixed(1), importMs, searchMs, sortMs, firstSqlMs: sqlMs, heapMB });
      process.stderr.write(`  ${fmt} rows done\n`);
      await page.close();
      fs.unlinkSync(file);
    }
    await browser.close();
  } finally {
    server?.kill();
  }
  console.log('| rows | file MB | import → grid | search | sort | first SQL query | JS heap MB |');
  console.log('| ---: | ---: | ---: | ---: | ---: | ---: | ---: |');
  for (const r of results) {
    console.log(`| ${r.rows.toLocaleString('en-US')} | ${r.sizeMB} | ${r.importMs} | ${Math.max(0, r.searchMs)} | ${r.sortMs} | ${r.firstSqlMs} | ${r.heapMB ?? 'n/a'} |`);
  }
  console.log('\nHeadless Chromium; times in milliseconds, measured from the user action until the result is on screen.');
})();
