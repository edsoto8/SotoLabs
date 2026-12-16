/** Captures the documentation screenshots (docs/screenshots) from the production build. */
const { chromium } = require('playwright');
const path = require('node:path');

const out = path.join(__dirname, '..', 'docs', 'screenshots');
const base = process.env.BASE_URL || 'http://localhost:4173/';

(async () => {
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 2 });
  const shot = name => page.screenshot({ path: path.join(out, `${name}.png`) });
  await page.goto(base);
  await shot('01-start');
  await page.click('[data-sample="sales"]');
  await page.locator('.grid').waitFor();
  await page.getByRole('button', { name: 'Add filter' }).click();
  const card = page.locator('.filter-card').first();
  await card.getByLabel('Filter column').selectOption({ label: 'Amount' });
  await card.getByLabel('Condition').selectOption('gt');
  await card.getByLabel('Value').fill('500');
  await page.locator('.ghead', { hasText: 'Quantity' }).locator('.title').click();
  await page.locator('.ghead', { hasText: 'Quantity' }).locator('.title').click();
  await page.waitForTimeout(300);
  await shot('02-data-explorer');
  await page.locator('.grid-body .grid-row').nth(2).locator('.gcell:not(.rownum)').first().dblclick();
  await page.waitForTimeout(200);
  await shot('09-record-view');
  await page.getByRole('button', { name: 'Close record view' }).click();
  await page.getByRole('tab', { name: 'Column Profile' }).click();
  await page.getByRole('option', { name: /Amount/ }).click();
  await shot('03-column-profile');
  await page.getByRole('tab', { name: 'Pivot Table' }).click();
  await page.getByLabel('Add to Rows').selectOption({ label: 'Region' });
  await page.getByLabel('Add to Columns').selectOption({ label: 'Department' });
  await page.locator('label.field', { hasText: 'Value' }).locator('select').selectOption({ label: 'Amount' });
  await shot('04-pivot');
  await page.getByRole('tab', { name: 'Visualizations' }).click();
  await page.getByRole('button', { name: /Amount by Region/ }).click();
  await page.waitForTimeout(600);
  await shot('05-charts');
  await page.getByRole('tab', { name: 'SQL Workspace' }).click();
  await page.locator('.sql-editor .cm-content').click();
  await page.keyboard.press('Control+a');
  await page.keyboard.insertText(
    "SELECT Region,\n       strftime('%Y', OrderDate) AS year,\n       COUNT(*) AS orders,\n       ROUND(SUM(Amount), 2) AS revenue\nFROM dataset\nGROUP BY Region, year\nORDER BY revenue DESC;",
  );
  await page.keyboard.press('Control+Enter');
  await page.locator('.sql-toolbar', { hasText: 'rows ·' }).waitFor({ timeout: 30000 });
  await shot('06-sql');
  await page.getByRole('tab', { name: 'Transformations' }).click();
  await page.getByRole('radio', { name: /Calculated column/ }).click();
  await page.getByLabel('New column name').fill('Size');
  await page.getByLabel('Formula').fill('IF(Amount > 1000, "Large", "Small")');
  await page.getByRole('button', { name: 'Preview' }).click();
  await page.waitForTimeout(300);
  await shot('07-transformations');
  await page.getByRole('tab', { name: 'Data Explorer' }).click();
  await page.getByRole('button', { name: 'Dark mode' }).click();
  await page.waitForTimeout(300);
  await shot('08-dark-mode');
  await browser.close();
  console.log('saved to', out);
})();
