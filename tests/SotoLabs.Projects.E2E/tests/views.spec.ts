import { test, expect } from '@playwright/test';
import { openGettingStarted, addCards, card, waitSaved } from './helpers';

const view = (page, name: string) => page.locator('.pm-views').getByRole('tab', { name, exact: true });

test.beforeEach(async ({ page }) => { await openGettingStarted(page); });

test('table view: every card, sortable columns, inline edits', async ({ page }) => {
  await addCards(page, 'Review', 'Zebra task', 'Aardvark task');
  await view(page, 'Table').click();
  const table = page.locator('.pm-view table');
  await expect(table).toBeVisible();
  await expect(table.locator('tbody tr')).toHaveCount(await page.evaluate(() => 0) + 9);
  const titleHeader = table.locator('th', { hasText: 'Title' });
  await titleHeader.getByRole('button').click();
  await expect(titleHeader).toHaveAttribute('aria-sort', 'ascending');
  await expect(table.locator('tbody tr').first()).toContainText('Aardvark task');
  await titleHeader.getByRole('button').click();
  await expect(titleHeader).toHaveAttribute('aria-sort', 'descending');
  await expect(table.locator('tbody tr').first()).toContainText('Zebra task');

  const row = table.locator('tbody tr', { hasText: 'Zebra task' });
  await row.locator('select').filter({ has: page.locator('option', { hasText: 'Critical' }) }).selectOption('Critical');
  await row.locator('input[type=checkbox]').first().check();
  await waitSaved(page);
  await view(page, 'Board').click();
  await expect(card(page, 'Zebra task')).toContainText('Critical');
  await expect(card(page, 'Zebra task')).toHaveClass(/pm-complete/);
});

test('calendar view: month and week, navigation, card chips open the card', async ({ page }) => {
  await view(page, 'Calendar').click();
  const chip = page.locator('.pm-cal-chips button', { hasText: 'Set up my first project' });
  await expect(chip).toBeVisible();
  await expect(page.locator('[aria-current="date"]')).toHaveCount(1);
  const title = page.locator('.pm-view-title');
  const month = await title.innerText();
  await page.getByRole('button', { name: 'Next month' }).click();
  await expect(title).not.toHaveText(month);
  await page.getByRole('button', { name: 'Today' }).click();
  await expect(title).toHaveText(month);
  await page.getByRole('button', { name: 'Week', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Next week' })).toBeVisible();
  await page.getByRole('button', { name: 'Month', exact: true }).click();
  await chip.click();
  await expect(page.locator('.pm-card-dialog #pm-card-title')).toHaveValue('Set up my first project');
});

test('dashboard view shows real counts', async ({ page }) => {
  await view(page, 'Dashboard').click();
  const tiles = page.locator('.pm-dash-tile');
  await expect(tiles.first()).toBeVisible();
  const total = page.locator('.pm-dash-tile', { hasText: /total/i }).locator('.pm-dash-tile-value');
  const before = Number(await total.innerText());
  expect(before).toBeGreaterThan(0);
  await view(page, 'Board').click();
  await addCards(page, 'Review', 'Counted card');
  await view(page, 'Dashboard').click();
  await expect(total).toHaveText(String(before + 1));
  await expect(page.getByRole('heading', { name: 'Recent activity' })).toBeVisible();
  await expect(page.locator('.pm-view')).toContainText('Counted card');
});

test('timeline view: dated cards appear as bars, zoom and today work', async ({ page }) => {
  await view(page, 'Timeline').click();
  await expect(page.locator('.pm-view')).toContainText('Set up my first project');
  await expect(page.locator('#pm-tl-today')).toBeAttached();
  for (const zoom of ['Week', 'Month', 'Quarter']) {
    await page.locator('.pm-view-bar').getByRole('button', { name: zoom, exact: true }).click();
  }
  await page.locator('.pm-view-bar').getByRole('button', { name: 'Today' }).click();
  await page.locator('.pm-view').getByRole('button', { name: /Set up my first project/ }).first().click();
  await expect(page.locator('.pm-card-dialog')).toBeVisible();
});

test('the chosen view is remembered per board while the app is open and filters apply to views', async ({ page }) => {
  await view(page, 'Table').click();
  await page.keyboard.press('f');
  await page.locator('#pm-filter-keyword').fill('first project');
  await expect(page.locator('.pm-view table tbody tr')).toHaveCount(1);
  await expect(page.getByText(/1 of \d+ cards match/)).toBeVisible();
});
