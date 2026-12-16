import { expect, type Page, type Locator } from '@playwright/test';

/** Opens the Projects app and waits until data has loaded. */
export async function openProjects(page: Page, path = 'projects') {
  await page.goto(path);
  await expect(page.locator('.pm-main')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('.pm-save')).toBeVisible();
}

/** Opens the seeded "Getting Started" board. */
export async function openGettingStarted(page: Page) {
  await openProjects(page);
  await page.locator('.pm-tile', { hasText: 'Getting Started' }).first().click();
  await expect(page.locator('.pm-list').first()).toBeVisible();
}

export const list = (page: Page, name: string) => page.locator(`section.pm-list[aria-label^="${name} list"]`);

/** A card tile by its exact title. */
export const card = (page: Page, title: string) =>
  page.locator('.pm-card:not(.pm-drag-ghost)').filter({ has: page.locator('.pm-card-title-text', { hasText: new RegExp(`^\\s*${escapeRegex(title)}\\s*$`) }) });

export const escapeRegex = (s: string) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

/** Answers the confirmation dialog, typing the required text if there is a field for it. */
export async function confirm(page: Page, typed?: string) {
  if (typed !== undefined) await page.locator('#pm-confirm-text').fill(typed);
  await page.locator('#pm-confirm-ok').click();
}

/** Card titles in a list, in display order. */
export async function titles(page: Page, listName: string): Promise<string[]> {
  return (await list(page, listName).locator('.pm-card-title-text').allInnerTexts()).map((t) => t.trim());
}

/** Waits until the header says everything is saved to IndexedDB. */
export async function waitSaved(page: Page) {
  await expect(page.locator('.pm-save')).toHaveAttribute('data-state', 'Saved', { timeout: 10_000 });
}

/** Adds cards to a list through its composer. */
export async function addCards(page: Page, listName: string, ...cardTitles: string[]) {
  await list(page, listName).getByRole('button', { name: 'Add a card' }).click();
  const composer = list(page, listName).locator('textarea[aria-label="New card title"]');
  await expect(composer).toBeFocused();
  for (const t of cardTitles) {
    await composer.fill(t);
    await composer.press('Enter');
    await expect(list(page, listName).locator('.pm-card-title-text', { hasText: t })).toBeVisible();
  }
  await composer.press('Escape');
}

/** Drags with the mouse from one element to a point inside another (pointer-event based drag and drop). */
export async function mouseDrag(page: Page, from: Locator, to: Locator, position: 'top' | 'bottom' | 'center' = 'center') {
  const a = await from.boundingBox();
  const b = await to.boundingBox();
  if (!a || !b) throw new Error('element not visible');
  const x = b.x + b.width / 2;
  const y = position === 'top' ? b.y + 4 : position === 'bottom' ? b.y + b.height - 4 : b.y + b.height / 2;
  await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
  await page.mouse.down();
  await page.mouse.move(a.x + a.width / 2 + 8, a.y + a.height / 2 + 8, { steps: 4 });
  await page.mouse.move(x, y, { steps: 20 });
  await page.waitForTimeout(100);
  await page.mouse.up();
}

/** Opens the board's "⋯" menu and clicks an item. */
export async function boardMenu(page: Page, item: string | RegExp) {
  await page.locator('.pm-board-toolbar .pm-menu-wrap').last().locator('button').first().click();
  await page.locator('.pm-popover').getByText(item).click();
}
