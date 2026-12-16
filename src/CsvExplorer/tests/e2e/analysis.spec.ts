import { expect, test } from '@playwright/test';
import { downloadText, openSample, pasteData } from './helpers';

test.describe('analysis', () => {
  test('group by region with a sum', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('tab', { name: 'Group By' }).click();
    await page.getByLabel('Add to Group columns').selectOption({ label: 'Region' });
    await page.getByRole('button', { name: 'Add aggregation' }).click();
    const second = page.locator('.filter-card').nth(1);
    await second.getByLabel('Column to aggregate').selectOption({ label: 'Amount' });
    await second.getByLabel('Aggregation', { exact: true }).selectOption('sum');
    await expect(page.locator('.explorer-bar')).toContainText('5 groups from 1,000 rows');
    await expect(page.locator('.grid-header')).toContainText('Sum of Amount');
    await expect(page.locator('.grid-body .grid-row')).toHaveCount(5);
  });

  test('pivot table with grand totals and export', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('tab', { name: 'Pivot Table' }).click();
    await page.getByLabel('Add to Rows').selectOption({ label: 'Region' });
    await page.getByLabel('Add to Columns').selectOption({ label: 'Department' });
    const table = page.getByRole('table', { name: 'Pivot table' });
    await expect(table).toBeVisible();
    await expect(table.locator('tbody tr')).toHaveCount(5);
    await expect(table.locator('tfoot')).toContainText('Grand total');
    // Grand total of a row count equals the number of rows.
    await expect(table.locator('tfoot td.total')).toHaveText('1,000');
    await page.locator('.main-panel').getByRole('button', { name: 'Export' }).click();
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: /CSV/ }).click()]);
    const csv = await downloadText(download);
    expect(csv.split('\r\n')[0]).toContain('Region');
    expect(csv).toContain('Grand total');
  });

  test('charts: suggestion, data table and PNG export', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('tab', { name: 'Visualizations' }).click();
    await expect(page.locator('.chart-box canvas')).toBeVisible();
    await page.getByRole('button', { name: /Amount by Region/ }).click();
    await expect(page.locator('.chart-layout')).toContainText('Bar chart of Sum of Amount by Region');
    await page.getByRole('button', { name: /Show data table/ }).click();
    await expect(page.getByRole('table', { name: 'Chart data' }).locator('tbody tr')).toHaveCount(5);
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Export PNG' }).click()]);
    expect(download.suggestedFilename()).toMatch(/\.png$/);
  });

  test('chart responds to filters', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByLabel('Search the data').fill('North');
    await page.getByRole('tab', { name: 'Visualizations' }).click();
    await page.getByRole('button', { name: /Amount by Region/ }).click();
    await page.getByRole('button', { name: /Show data table/ }).click();
    await expect(page.getByRole('table', { name: 'Chart data' }).locator('tbody tr')).toHaveCount(1);
  });
});

test.describe('SQL workspace', () => {
  test('runs a query, records history and exports the result', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('tab', { name: 'SQL Workspace' }).click();
    const editor = page.locator('.sql-editor .cm-content');
    await editor.click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.insertText('SELECT Region, COUNT(*) AS orders, ROUND(SUM(Amount), 2) AS total FROM dataset GROUP BY Region ORDER BY Region');
    await page.keyboard.press('ControlOrMeta+Enter');
    await expect(page.locator('.sql-toolbar')).toContainText('5 rows', { timeout: 30_000 });
    await expect(page.locator('.sql-results .grid-header')).toContainText('orders');
    await expect(page.locator('.sql-results .grid-body .grid-row').first()).toContainText('Central');
    await page.getByRole('tab', { name: /History/ }).click();
    await expect(page.getByRole('list', { name: 'Query history' }).locator('li')).toHaveCount(1);

    await page.locator('.main-panel').getByRole('button', { name: 'Export' }).click();
    const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('menuitem', { name: /JSON/ }).click()]);
    const json = JSON.parse(await downloadText(download));
    expect(json).toHaveLength(5);
    expect(json[0]).toHaveProperty('orders');
  });

  test('explains errors helpfully', async ({ page }) => {
    await pasteData(page, 'Unit Price,qty\n1.5,2\n2,3');
    await page.getByRole('tab', { name: 'SQL Workspace' }).click();
    await page.locator('.sql-editor .cm-content').click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.insertText('SELECT price FROM dataset');
    await page.getByRole('button', { name: /Run/ }).click();
    const alert = page.locator('.sql-results [role=alert]');
    await expect(alert).toContainText('Column price does not exist', { timeout: 30_000 });
    await expect(alert).toContainText('"Unit Price"');

    await page.locator('.sql-editor .cm-content').click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.insertText('SELECT * FROM people');
    await page.getByRole('button', { name: /Run/ }).click();
    await expect(alert).toContainText('Your data is in the table named "dataset"');
  });
});

test.describe('transformations', () => {
  test('calculated column, undo, redo and reset', async ({ page }) => {
    await pasteData(page, 'item,price,qty\nPen,1.5,4\nBook,12,2\nBag,30,1');
    await page.getByRole('tab', { name: 'Transformations' }).click();
    await page.getByRole('radio', { name: /Calculated column/ }).click();
    await page.getByLabel('New column name').fill('Total');
    await page.getByLabel('Formula').fill('price * qty');
    await expect(page.getByText('Formula is valid.')).toBeVisible();
    await page.getByRole('button', { name: 'Apply step' }).click();
    await expect(page.getByRole('list', { name: 'Transformation history' })).toContainText('Add Total = price * qty');
    await expect(page.locator('.metric', { hasText: 'Columns' }).locator('.metric-value')).toHaveText('4');

    await page.getByRole('tab', { name: 'Data Explorer' }).click();
    await expect(page.locator('.grid-header')).toContainText('Total');
    await expect(page.locator('.grid-body .grid-row').first()).toContainText('6');

    await page.locator('.grid').click();
    await page.keyboard.press('ControlOrMeta+z');
    await expect(page.locator('.grid-header')).not.toContainText('Total');
    await page.keyboard.press('ControlOrMeta+Shift+z');
    await expect(page.locator('.grid-header')).toContainText('Total');

    await page.getByRole('tab', { name: 'Transformations' }).click();
    page.once('dialog', d => d.accept());
    await page.getByRole('button', { name: 'Reset' }).click();
    await expect(page.getByRole('list', { name: 'Transformation history' }).locator('li')).toHaveCount(1);
    await expect(page.locator('.metric', { hasText: 'Columns' }).locator('.metric-value')).toHaveText('3');
  });

  test('rejects unsafe or invalid formulas', async ({ page }) => {
    await pasteData(page, 'a,b\n1,2');
    await page.getByRole('tab', { name: 'Transformations' }).click();
    await page.getByRole('radio', { name: /Calculated column/ }).click();
    await page.getByLabel('New column name').fill('x');
    await page.getByLabel('Formula').fill('constructor.constructor("alert(1)")()');
    await expect(page.locator('#expression-status .callout.error')).toBeVisible();
    await page.getByLabel('Formula').fill('[b] + 1');
    await expect(page.getByText('Formula is valid.')).toBeVisible();
  });

  test('find and replace with preview', async ({ page }) => {
    await pasteData(page, 'city\nNew York\nNew Delhi\nOslo');
    await page.getByRole('tab', { name: 'Transformations' }).click();
    await page.getByRole('radio', { name: /Find and replace/ }).click();
    await page.locator('.select-list').getByText('city').click();
    await page.getByLabel('Find', { exact: true }).fill('New');
    await page.getByLabel('Replace with').fill('Old');
    await page.getByRole('button', { name: 'Preview' }).click();
    await expect(page.getByRole('grid', { name: 'Transformation preview' })).toContainText('Old York');
    await page.getByRole('button', { name: 'Apply step' }).click();
    await page.getByRole('tab', { name: 'Data Explorer' }).click();
    await expect(page.locator('.grid-body')).toContainText('Old Delhi');
  });
});
