import { test, expect } from '@playwright/test';
import { openGettingStarted, list, titles, addCards, card, waitSaved, confirm } from './helpers';
import path from 'node:path';
import { writeFileSync, mkdtempSync } from 'node:fs';
import os from 'node:os';

test.beforeEach(async ({ page }) => { await openGettingStarted(page); });

test('add cards with the composer; Enter keeps it open and titles never merge', async ({ page }) => {
  await addCards(page, 'Review', 'First review', 'Second review', 'Third review');
  expect(await titles(page, 'Review')).toEqual(['First review', 'Second review', 'Third review']);
  await waitSaved(page);
  await page.reload();
  await expect(list(page, 'Review')).toBeVisible({ timeout: 60_000 });
  expect(await titles(page, 'Review')).toEqual(['First review', 'Second review', 'Third review']);
});

test('card details: edit everything and it persists after reload', async ({ page }) => {
  await addCards(page, 'Review', 'Detailed card');
  await card(page, 'Detailed card').click();
  const dialog = page.locator('.pm-card-dialog');
  await expect(dialog).toBeVisible();

  await dialog.locator('#pm-card-title').fill('Detailed card renamed');
  await dialog.locator('#pm-card-title').press('Enter');
  await dialog.locator('#pm-cd-priority').selectOption('Critical');
  await dialog.locator('#pm-cd-start').fill('2026-12-01');
  await dialog.locator('#pm-cd-due').fill('2026-12-31');
  await dialog.locator('#pm-cd-due').blur();

  await dialog.getByRole('button', { name: 'Edit labels' }).click();
  await page.locator('.pm-popover label', { hasText: 'Feature' }).click();
  await page.keyboard.press('Escape');
  await expect(page.locator('.pm-popover')).toHaveCount(0);
  await expect(dialog).toBeVisible(); // Escape closed only the popover

  await dialog.locator('.pm-desc-empty').click();
  await dialog.locator('#pm-cd-desc').fill('Intro with **bold**, `code` and https://example.com/a_b_c\n- one\n- two');
  await dialog.locator('#pm-cd-desc').press('Control+Enter');
  const desc = dialog.locator('.pm-desc-view');
  await expect(desc.locator('strong')).toHaveText('bold');
  await expect(desc.locator('code')).toHaveText('code');
  await expect(desc.locator('a')).toHaveAttribute('href', 'https://example.com/a_b_c');
  await expect(desc.locator('a')).toHaveAttribute('rel', /noopener/);
  await expect(desc.locator('li')).toHaveCount(2);

  await dialog.getByRole('button', { name: 'Checklist' }).click();
  await page.locator('.pm-popover button[type=submit]').click();
  await dialog.getByRole('button', { name: 'Add an item' }).click();
  const item = dialog.locator('textarea[aria-label="New item"]');
  await item.fill('Step one'); await item.press('Enter');
  await item.fill('Step two'); await item.press('Enter');
  await item.press('Escape');
  await dialog.locator('.pm-checklist input[type=checkbox]').first().check();
  await expect(dialog.locator('[role=progressbar]')).toHaveAttribute('aria-valuenow', '50');

  await dialog.locator('textarea[aria-label="New comment"]').fill('A note for later');
  await dialog.getByRole('button', { name: 'Save comment' }).click();
  await expect(dialog.locator('.pm-comment-body')).toHaveText('A note for later');

  await page.keyboard.press('Escape');
  await expect(dialog).toHaveCount(0);
  const tile = card(page, 'Detailed card renamed');
  await expect(tile).toContainText('Feature');
  await expect(tile).toContainText('Critical');
  await expect(tile).toContainText('1/2');

  await waitSaved(page);
  await page.reload();
  await card(page, 'Detailed card renamed').click();
  await expect(page.locator('.pm-card-dialog #pm-cd-priority')).toHaveValue('Critical');
  await expect(page.locator('.pm-card-dialog #pm-cd-due')).toHaveValue('2026-12-31');
  await expect(page.locator('.pm-card-dialog .pm-comment-body')).toHaveText('A note for later');
  await expect(page.locator('.pm-card-dialog .pm-activity li').first()).toBeVisible();
});

test('unsaved description drafts survive closing the dialog and a reload', async ({ page }) => {
  await addCards(page, 'Review', 'Draft card');
  await card(page, 'Draft card').click();
  await page.locator('.pm-desc-empty').click();
  await page.locator('#pm-cd-desc').fill('Half-written thoughts');
  await page.waitForTimeout(700); // draft debounce
  await page.reload();
  // The open card is part of the URL, so the dialog comes back by itself.
  await expect(page.locator('.pm-card-dialog')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('.pm-draft-note')).toBeVisible();
  await expect(page.locator('#pm-cd-desc')).toHaveValue('Half-written thoughts');
});

test('user content is never executed as HTML', async ({ page }) => {
  await addCards(page, 'Review', '<img src=x onerror="window.__xss=1">');
  await card(page, '<img src=x onerror="window.__xss=1">').click();
  await page.locator('.pm-desc-empty').click();
  await page.locator('#pm-cd-desc').fill('<script>window.__xss=2</script> [x](javascript:window.__xss=3) <img src=x onerror=window.__xss=4>');
  await page.locator('#pm-cd-desc').press('Control+Enter');
  await page.locator('.pm-desc-view').click({ position: { x: 5, y: 5 } }).catch(() => {});
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => (window as any).__xss)).toBeUndefined();
  expect(await page.locator('.pm-card-dialog script, .pm-card-dialog img[src=x], .pm-card-dialog a[href^="javascript"]').count()).toBe(0);
});

test('attachments: upload, preview and download; unsafe types and oversized files are refused', async ({ page }) => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'pm-'));
  const txt = path.join(dir, 'notes.txt'); writeFileSync(txt, 'hello from a text file');
  const exe = path.join(dir, 'tool.exe'); writeFileSync(exe, 'MZ');
  const big = path.join(dir, 'big.csv'); writeFileSync(big, Buffer.alloc(11 * 1024 * 1024, 65));
  await addCards(page, 'Review', 'With files');
  await card(page, 'With files').click();
  const input = page.locator('.pm-card-dialog input[type=file]');
  await input.setInputFiles(txt);
  await expect(page.locator('.pm-attachment', { hasText: 'notes.txt' })).toBeVisible();
  await page.locator('.pm-attachment', { hasText: 'notes.txt' }).getByRole('button', { name: 'Preview' }).click();
  await expect(page.locator('.pm-preview-text')).toHaveText('hello from a text file');
  await page.keyboard.press('Escape');
  await expect(page.locator('.pm-preview-text')).toHaveCount(0);
  await expect(page.locator('.pm-card-dialog')).toBeVisible();
  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.locator('.pm-attachment', { hasText: 'notes.txt' }).getByRole('button', { name: 'Download' }).click(),
  ]);
  expect(download.suggestedFilename()).toBe('notes.txt');

  await input.setInputFiles(exe);
  await expect(page.locator('.pm-toast', { hasText: 'tool.exe' })).toBeVisible();
  await input.setInputFiles(big);
  await expect(page.locator('.pm-toast', { hasText: 'big.csv' })).toBeVisible();
  await expect(page.locator('.pm-attachment')).toHaveCount(1);

  // A GitHub link is recognised.
  await page.locator('.pm-card-dialog').getByRole('button', { name: 'Link', exact: true }).click();
  await page.locator('#pm-link-url').fill('https://github.com/acme/rocket/pull/7#discussion');
  await page.locator('.pm-popover button[type=submit]').click();
  await expect(page.locator('.pm-attachment', { hasText: 'GitHub pull request' })).toBeVisible();
  await page.locator('#pm-link-url').isHidden();
});

test('an SVG attachment is previewed as a PNG, so its script can never run in the app', async ({ page }) => {
  const dir = mkdtempSync(path.join(os.tmpdir(), 'pm-'));
  const svg = path.join(dir, 'logo.svg');
  writeFileSync(svg, '<svg xmlns="http://www.w3.org/2000/svg" width="40" height="20"><script>window.parent.pwned = 1</script><rect width="40" height="20" fill="red"/></svg>');
  await addCards(page, 'Review', 'Vector');
  await card(page, 'Vector').click();
  await page.locator('.pm-card-dialog input[type=file]').setInputFiles(svg);
  const thumb = page.locator('.pm-attachment', { hasText: 'logo.svg' }).locator('img');
  await expect(thumb).toBeVisible();
  const src = await thumb.getAttribute('src');
  expect(src).toMatch(/^blob:/);
  const type = await page.evaluate(async (url) => (await (await fetch(url!)).blob()).type, src);
  expect(type).toBe('image/png');
  expect(await page.evaluate(() => (window as any).pwned)).toBeUndefined();
});

test('complete, archive, restore and delete a card with undo', async ({ page }) => {
  await addCards(page, 'Review', 'Lifecycle');
  const tile = card(page, 'Lifecycle');
  await tile.getByRole('button', { name: 'Mark complete' }).click();
  await expect(tile).toHaveClass(/pm-complete/);

  await tile.click();
  await page.locator('.pm-card-dialog').getByRole('button', { name: 'Archive' }).click();
  await expect(card(page, 'Lifecycle')).toHaveCount(0);
  await page.keyboard.press('Control+z');
  await expect(card(page, 'Lifecycle')).toHaveCount(1);
  await page.keyboard.press('Control+Shift+z');
  await expect(card(page, 'Lifecycle')).toHaveCount(0);

  await waitSaved(page);
  await page.goto('projects/archive');
  const row = page.locator('.pm-archive-list li', { hasText: 'Lifecycle' });
  await expect(row).toBeVisible({ timeout: 60_000 });
  await row.getByRole('button', { name: 'Restore' }).click();
  await expect(row).toHaveCount(0);
  await waitSaved(page);
  await page.goBack();
  await expect(card(page, 'Lifecycle')).toHaveCount(1);

  await card(page, 'Lifecycle').click();
  await page.locator('.pm-card-dialog').getByRole('button', { name: 'Archive' }).click();
  await waitSaved(page);
  await page.goto('projects/archive');
  await page.locator('.pm-archive-list li', { hasText: 'Lifecycle' }).getByRole('button', { name: 'Delete' }).click();
  await confirm(page);
  await expect(page.locator('.pm-archive-list li', { hasText: 'Lifecycle' })).toHaveCount(0);
  await waitSaved(page);
  await page.reload();
  await expect(page.getByRole('heading', { name: /Archive/ })).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('.pm-archive-list li', { hasText: 'Lifecycle' })).toHaveCount(0);
});

test('move and copy a card to another board through the dialog', async ({ page }) => {
  await addCards(page, 'Review', 'Traveller');
  // Second board
  await page.getByRole('button', { name: 'Create' }).first().click();
  await page.locator('.pm-popover').getByText('Board', { exact: false }).first().click();
  await page.locator('#pm-board-name').fill('Destination');
  await page.getByRole('radio', { name: /Personal Task Management/ }).click();
  await page.getByRole('button', { name: 'Create board' }).click();
  await expect(list(page, 'Inbox')).toBeVisible();
  await page.goBack();
  await card(page, 'Traveller').click();
  await page.locator('.pm-card-dialog').getByRole('button', { name: 'Copy', exact: true }).click();
  await page.locator('#pm-mc-board').selectOption({ label: 'Destination' });
  await page.locator('#pm-mc-list').selectOption({ label: 'Today' });
  await page.getByRole('button', { name: 'Copy', exact: true }).last().click();
  await page.locator('.pm-card-dialog').getByRole('button', { name: 'Move', exact: true }).click();
  await page.locator('#pm-mc-board').selectOption({ label: 'Destination' });
  await page.getByRole('button', { name: 'Move', exact: true }).last().click();
  await page.keyboard.press('Escape');
  await expect(card(page, 'Traveller')).toHaveCount(0);
  await page.locator('.pm-sidebar').getByText('Destination').click();
  await expect(list(page, 'Today').locator('.pm-card-title-text', { hasText: 'Traveller' })).toBeVisible();
  await expect(list(page, 'Inbox').locator('.pm-card-title-text', { hasText: 'Traveller' })).toBeVisible();
});
