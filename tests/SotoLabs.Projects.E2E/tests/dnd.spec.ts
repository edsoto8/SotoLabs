import { test, expect } from '@playwright/test';
import { openGettingStarted, list, titles, addCards, card, mouseDrag, waitSaved } from './helpers';

test.beforeEach(async ({ page }) => { await openGettingStarted(page); });

test('drag a card to another list and reorder within a list; order persists', async ({ page }) => {
  await addCards(page, 'Review', 'R1', 'R2', 'R3');
  await mouseDrag(page, card(page, 'R3'), card(page, 'R1'), 'top');
  await expect.poll(() => titles(page, 'Review')).toEqual(['R3', 'R1', 'R2']);

  const before = await titles(page, 'Backlog');
  await mouseDrag(page, card(page, before[0]), list(page, 'Review').locator('.pm-card').last(), 'bottom');
  await expect.poll(() => titles(page, 'Review')).toEqual(['R3', 'R1', 'R2', before[0]]);
  expect(await titles(page, 'Backlog')).toEqual(before.slice(1));

  await waitSaved(page);
  await page.reload();
  await expect(list(page, 'Review')).toBeVisible({ timeout: 60_000 });
  expect(await titles(page, 'Review')).toEqual(['R3', 'R1', 'R2', before[0]]);
});

test('dropping a card on the Done list completes it (default automation rule) and leaving reopens it', async ({ page }) => {
  await addCards(page, 'Review', 'Ship it');
  await list(page, 'Done').scrollIntoViewIfNeeded();
  await mouseDrag(page, card(page, 'Ship it'), list(page, 'Done').locator('.pm-list-head'), 'bottom');
  await expect(card(page, 'Ship it')).toHaveClass(/pm-complete/);
  await mouseDrag(page, card(page, 'Ship it'), list(page, 'Review').locator('.pm-cards, [data-list-cards]').first(), 'center');
  await expect(card(page, 'Ship it')).not.toHaveClass(/pm-complete/);
});

test('Escape cancels a drag and nothing moves', async ({ page }) => {
  const before = await titles(page, 'Backlog');
  const a = await card(page, before[0]).boundingBox();
  const b = await list(page, 'Review').boundingBox();
  await page.mouse.move(a!.x + 20, a!.y + 10);
  await page.mouse.down();
  await page.mouse.move(b!.x + 50, b!.y + 60, { steps: 15 });
  await expect(page.locator('.pm-drag-ghost')).toHaveCount(1);
  await page.keyboard.press('Escape');
  await page.mouse.up();
  await expect(page.locator('.pm-drag-ghost')).toHaveCount(0);
  expect(await titles(page, 'Backlog')).toEqual(before);
});

test('lists can be reordered by dragging their header', async ({ page }) => {
  const names = async () => (await page.locator('section.pm-list').evaluateAll(els => els.map(e => e.getAttribute('aria-label')!.split(' list')[0])));
  expect((await names()).slice(0, 2)).toEqual(['Backlog', 'To Do']);
  await mouseDrag(page, list(page, 'Backlog').locator('.pm-list-head'), list(page, 'In Progress').locator('.pm-list-head'), 'center');
  await expect.poll(async () => (await names()).indexOf('Backlog')).toBeGreaterThan(0);
});

test('keyboard: Shift+Arrow moves the focused card between and within lists', async ({ page }) => {
  await addCards(page, 'Review', 'K1', 'K2');
  await card(page, 'K2').focus();
  await page.keyboard.press('Shift+ArrowUp');
  await expect.poll(() => titles(page, 'Review')).toEqual(['K2', 'K1']);
  await expect(card(page, 'K2')).toBeFocused();
  await page.keyboard.press('Shift+ArrowRight');
  await expect.poll(() => titles(page, 'Done')).toContain('K2');
  await expect(card(page, 'K2')).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(page.locator('.pm-card-dialog')).toBeVisible();
});
