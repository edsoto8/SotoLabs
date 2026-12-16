import { expect, test } from '@playwright/test';
import { downloadText, gridCellTexts, openSample, pasteData, rowCount } from './helpers';

test.describe('import', () => {
  test('shows the empty state with samples and a privacy note', async ({ page }) => {
    await page.goto('./');
    await expect(page.getByRole('heading', { name: 'Explore a CSV file' })).toBeVisible();
    await expect(page.locator('[data-sample]')).toHaveCount(3);
    await expect(page.getByText('never uploaded, logged or saved')).toBeVisible();
  });

  test('pasted CSV is parsed with detected types', async ({ page }) => {
    await pasteData(page, 'name,joined,score,active\nAda,2024-01-05,91.5,true\nGrace,2023-11-30,88,false\nLinus,,79,true');
    await expect(page.getByTestId('row-count')).toContainText('3 of 3 rows');
    const headers = page.locator('.grid-header .ghead:not(.rownum)');
    await expect(headers).toHaveCount(4);
    await expect(headers.nth(1)).toContainText('Date');
    await expect(headers.nth(2)).toContainText('123');
    await expect(headers.nth(3)).toContainText('T/F');
  });

  test('semicolon file with malformed rows reports a warning', async ({ page }) => {
    await openSample(page, 'messy');
    await expect(page.locator('.toast')).toContainText('unexpected number of fields');
    await expect(page.locator('.status-bar')).toContainText('malformed rows');
  });

  test('file upload through the toolbar', async ({ page }) => {
    await page.goto('./');
    await page.getByTestId('file-input').setInputFiles({
      name: 'cities.tsv',
      mimeType: 'text/tab-separated-values',
      buffer: Buffer.from('city\tpopulation\nOslo\t709000\nLima\t10000000\n'),
    });
    await expect(page.getByTestId('row-count')).toContainText('2 of 2 rows');
    await expect(page.locator('.status-bar')).toContainText('cities.tsv');
  });

  test('values are rendered as text, never as HTML', async ({ page }) => {
    await page.addInitScript(() => ((window as unknown as { pwned: boolean }).pwned = false));
    await pasteData(page, 'id,payload\n1,"<img src=x onerror=""window.pwned=true"">"\n2,<script>window.pwned=true</script>\n3,<b>bold</b>');
    await expect(page.locator('.grid-body')).toContainText('<img src=x onerror="window.pwned=true">');
    await expect(page.locator('.grid-body')).toContainText('<b>bold</b>');
    await expect(page.locator('.grid-body img, .grid-body script, .grid-body b')).toHaveCount(0);
    expect(await page.evaluate(() => (window as unknown as { pwned: boolean }).pwned)).toBe(false);
  });
});

test.describe('data explorer', () => {
  test('global search narrows the rows', async ({ page }) => {
    await openSample(page, 'sales');
    await expect(page.getByTestId('row-count')).toContainText('1,000 of 1,000 rows');
    await page.getByLabel('Search the data').fill('Laptop');
    await expect.poll(() => rowCount(page)).not.toContain('1,000 of');
    const firstProducts = await gridCellTexts(page, 4, 5);
    expect(firstProducts.every(p => p === 'Laptop')).toBe(true);
  });

  test('filters by number and text with AND, then clears', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('button', { name: 'Add filter' }).click();
    const card = page.locator('.filter-card').first();
    await card.getByLabel('Filter column').selectOption({ label: 'Region' });
    await card.getByLabel('Condition').selectOption('equals');
    await card.getByLabel('Value').fill('north');
    await expect.poll(() => rowCount(page)).not.toContain('1,000 of');
    const regions = await gridCellTexts(page, 2, 10);
    expect(new Set(regions)).toEqual(new Set(['North']));
    const northCount = await rowCount(page);

    await page.getByRole('button', { name: 'Add filter' }).click();
    const second = page.locator('.filter-card').nth(1);
    await second.getByLabel('Filter column').selectOption({ label: 'Quantity' });
    await second.getByLabel('Condition').selectOption('gt');
    await second.getByLabel('Value').fill('10');
    await expect.poll(() => rowCount(page)).not.toBe(northCount);
    const quantities = await gridCellTexts(page, 6, 10);
    expect(quantities.every(q => Number(q) > 10)).toBe(true);
    await expect(page.locator('.chips .chip.accent')).toHaveCount(2);

    await page.getByRole('button', { name: 'Clear filters' }).click();
    await expect(page.getByTestId('row-count')).toContainText('1,000 of 1,000 rows');
  });

  test('clicking a header sorts; shift-click adds a second key', async ({ page }) => {
    await openSample(page, 'sales');
    const quantityHeader = page.locator('.ghead', { hasText: 'Quantity' });
    await quantityHeader.locator('.title').click();
    await expect(page.locator('.chips')).toContainText('Sorted by Quantity ↑');
    const ascending = (await gridCellTexts(page, 6, 20)).map(Number);
    expect([...ascending].sort((a, b) => a - b)).toEqual(ascending);
    await quantityHeader.locator('.title').click();
    await expect(page.locator('.chips')).toContainText('Sorted by Quantity ↓');
    await page.locator('.ghead', { hasText: 'Region' }).locator('.title').click({ modifiers: ['Shift'] });
    await expect(page.locator('.chips')).toContainText('Sorted by Quantity ↓, Region ↑');
    await page.getByRole('button', { name: 'Clear sort' }).click();
    await expect(page.locator('.chips')).not.toContainText('Sorted by');
  });

  test('copy cells as tab-separated text', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    await pasteData(page, 'a,b\n1,x\n2,y\n3,z');
    await page.locator('.grid-body .grid-row').nth(0).locator('.gcell:not(.rownum)').nth(0).click();
    await page.locator('.grid-body .grid-row').nth(1).locator('.gcell:not(.rownum)').nth(1).click({ modifiers: ['Shift'] });
    await page.keyboard.press('ControlOrMeta+c');
    await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toBe('1\tx\n2\ty');
  });

  test('copy neutralises formulas and survives hiding a selected column', async ({ page, context }) => {
    await context.grantPermissions(['clipboard-read', 'clipboard-write']);
    const errors: string[] = [];
    page.on('pageerror', e => errors.push(e.message));
    await pasteData(page, 'a,b,c\n=1+2,x,1\n-5,y,2');
    await page.locator('.grid').click();
    await page.keyboard.press('ControlOrMeta+a');
    await page.keyboard.press('ControlOrMeta+c');
    await expect.poll(() => page.evaluate(() => navigator.clipboard.readText())).toBe("'=1+2\tx\t1\n-5\ty\t2");
    // Hiding a column clears the range instead of leaving it pointing past the end.
    await page.getByRole('button', { name: 'Options for c' }).click();
    await page.getByRole('menuitem', { name: 'Hide column' }).click();
    await page.locator('.grid').focus();
    await page.keyboard.press('ControlOrMeta+c');
    expect(errors).toEqual([]);
  });

  test('exports filtered rows as CSV with spreadsheet-safe values', async ({ page }) => {
    await pasteData(page, 'name,formula,n\nA,=1+2,5\nB,@SUM(A1),-3\nC,plain,7');
    const exportCsv = async () => {
      await page.getByRole('button', { name: 'Export' }).first().click();
      const dialog = page.getByRole('dialog', { name: 'Export data' });
      await expect(dialog).toBeVisible();
      const [download] = await Promise.all([page.waitForEvent('download'), dialog.getByRole('button', { name: 'Download' }).click()]);
      return downloadText(download);
    };
    // Formulas are neutralised; negative numbers are left alone.
    expect(await exportCsv()).toBe("name,formula,n\r\nA,'=1+2,5\r\nB,'@SUM(A1),-3\r\nC,plain,7\r\n");
    await page.getByLabel('Search the data').fill('plain');
    await expect(page.getByTestId('row-count')).toContainText('1 of 3 rows');
    expect(await exportCsv()).toBe('name,formula,n\r\nC,plain,7\r\n');
  });
});

test.describe('workspace', () => {
  test('keyboard shortcuts switch tabs and toggle the theme', async ({ page }) => {
    await openSample(page, 'sales');
    await page.locator('.grid').click();
    await page.keyboard.press('Alt+2');
    await expect(page.getByRole('tab', { name: 'Column Profile' })).toHaveAttribute('aria-selected', 'true');
    await page.getByRole('button', { name: /Dark mode|Light mode/ }).click();
    const theme = await page.evaluate(() => document.documentElement.dataset.theme);
    expect(['dark', 'light']).toContain(theme);
    await page.keyboard.press('?');
    await expect(page.getByRole('dialog', { name: 'Keyboard shortcuts' })).toBeVisible();
  });

  test('column profile shows statistics for a numeric column', async ({ page }) => {
    await openSample(page, 'sales');
    await page.getByRole('tab', { name: 'Column Profile' }).click();
    await page.getByRole('option', { name: /Amount/ }).click();
    await expect(page.getByRole('heading', { name: 'Statistics' })).toBeVisible();
    await expect(page.getByRole('heading', { name: 'Percentiles' })).toBeVisible();
    await expect(page.locator('.kv')).toContainText(['Median']);
  });
});
