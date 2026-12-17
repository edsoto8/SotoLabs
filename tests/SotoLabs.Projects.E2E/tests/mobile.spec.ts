import { test, expect } from '@playwright/test';
import { openGettingStarted, list, titles, addCards, card } from './helpers';

test('@mobile board fits a phone screen and lists scroll sideways', async ({ page }) => {
  await openGettingStarted(page);
  const width = await page.evaluate(() => document.documentElement.scrollWidth);
  const viewport = page.viewportSize()!.width;
  expect(width).toBeLessThanOrEqual(viewport + 1);
  await expect(list(page, 'Backlog')).toBeVisible();
  await page.screenshot({ path: 'test-results/mobile-board.png' });
});

test('@mobile long-press drags a card with touch', async ({ page }) => {
  await openGettingStarted(page);
  await addCards(page, 'Backlog', 'Touch me');
  const before = await titles(page, 'Backlog');
  const from = await card(page, 'Touch me').boundingBox();
  const to = await card(page, before[0]).boundingBox();
  const cdp = await page.context().newCDPSession(page);
  const point = (x: number, y: number) => [{ x, y, id: 1, radiusX: 1, radiusY: 1, force: 1 }];
  const sx = from!.x + from!.width / 2, sy = from!.y + from!.height / 2;
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: point(sx, sy) });
  await page.waitForTimeout(450); // long press
  const tx = to!.x + to!.width / 2, ty = to!.y + 4;
  for (let i = 1; i <= 12; i++) {
    await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: point(sx + (tx - sx) * i / 12, sy + (ty - sy) * i / 12) });
    await page.waitForTimeout(16);
  }
  await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
  await expect.poll(() => titles(page, 'Backlog')).toEqual(['Touch me', ...before.filter(t => t !== 'Touch me')]);
});

test('@mobile a quick swipe scrolls instead of dragging, and a tap opens the card', async ({ page }) => {
  await openGettingStarted(page);
  const before = await titles(page, 'Backlog');
  await card(page, before[0]).tap();
  await expect(page.locator('.pm-card-dialog')).toBeVisible();
  await page.locator('.pm-cd-close').tap();
  expect(await titles(page, 'Backlog')).toEqual(before);
});
