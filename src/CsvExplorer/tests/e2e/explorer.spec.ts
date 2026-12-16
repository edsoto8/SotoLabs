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

test.describe('record view', () => {
  const card = (page: import('@playwright/test').Page) => page.locator('.record-card.active');
  const field = (page: import('@playwright/test').Page, name: string) =>
    card(page).locator('.record-field', { has: page.locator('.record-name', { hasText: new RegExp(`^${name}$`) }) }).locator('dd');

  test('shows the selected row as a card and steps through records', async ({ page }) => {
    await pasteData(page, 'name,city,score\nAda,London,91\nGrace,,88\nLinus,Helsinki,75\n');
    await page.getByRole('button', { name: 'Record view', exact: true }).click();
    await expect(page.getByRole('button', { name: 'Record view', exact: true })).toHaveAttribute('aria-pressed', 'true');
    // Nothing selected yet: the first record is shown.
    await expect(page.getByTestId('record-position')).toHaveText('1 of 3');

    // Selecting a row in the grid shows it.
    await page.locator('.grid-body .grid-row').nth(1).locator('.gcell:not(.rownum)').first().click();
    await expect(page.getByTestId('record-position')).toHaveText('2 of 3');
    await expect(field(page, 'name')).toHaveText('Grace');
    await expect(field(page, 'city')).toHaveText('empty');
    await expect(field(page, 'city')).toHaveClass(/null/);
    await expect(page.locator('.grid-row.row-active .rownum')).toHaveText('2');

    // Keyboard and buttons move between records; the grid follows.
    await page.locator('.record-list').focus();
    await page.keyboard.press('ArrowDown');
    await expect(field(page, 'name')).toHaveText('Linus');
    await expect(page.locator('.grid-row.row-active .rownum')).toHaveText('3');
    await expect(page.getByRole('button', { name: 'Next record' })).toBeDisabled();
    await page.getByRole('button', { name: 'Previous record' }).click();
    await page.getByRole('button', { name: 'Previous record' }).click();
    await expect(field(page, 'name')).toHaveText('Ada');

    // Clicking another card makes it current; the checkbox selects the row.
    await page.locator('.record-card', { hasText: 'Linus' }).locator('.record-name', { hasText: 'city' }).click();
    await expect(page.getByTestId('record-position')).toHaveText('3 of 3');
    await card(page).getByRole('checkbox').check();
    await expect(page.getByTestId('row-count')).toContainText('1 selected');

    // The cards follow sorting and filtering.
    await page.getByLabel('Search the data').fill('a');
    await expect(page.getByTestId('row-count')).toContainText('2 of 3 rows');
    await expect(page.locator('.record-card')).toHaveCount(2);
  });

  test('Enter or double-click opens the record view, and the choice is remembered', async ({ page }) => {
    await openSample(page, 'sales');
    await expect(page.locator('.record-panel')).toHaveCount(0);
    await page.locator('.grid-body .grid-row').nth(4).locator('.gcell:not(.rownum)').nth(1).dblclick();
    await expect(page.getByTestId('record-position')).toHaveText('5 of 1,000');
    await expect(field(page, 'OrderID')).toHaveText('SO-10005');
    // Scrolling the list shows later records as cards.
    await page.locator('.record-list').evaluate(n => (n.scrollTop += 5000));
    await expect(page.locator('.record-card', { hasText: 'Record 20' })).toBeVisible();

    await page.getByRole('button', { name: 'Close record view' }).click();
    await expect(page.locator('.record-panel')).toHaveCount(0);
    await page.locator('.grid-body .grid-row').nth(2).locator('.gcell:not(.rownum)').first().click();
    await page.keyboard.press('Enter');
    await expect(page.getByTestId('record-position')).toHaveText('3 of 1,000');

    await page.reload();
    await page.click('[data-sample="sales"]');
    await expect(page.locator('.record-panel')).toBeVisible();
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
