import { test, expect } from '@playwright/test';
import { openProjects, openGettingStarted, addCards, card, list, titles, waitSaved, boardMenu, confirm } from './helpers';
import path from 'node:path';
import { readFileSync, writeFileSync, mkdtempSync } from 'node:fs';
import os from 'node:os';
import { fileURLToPath } from 'node:url';

const fixtures = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../fixtures');
const tmp = () => mkdtempSync(path.join(os.tmpdir(), 'pm-data-'));

test('full backup with attachments; delete everything; restore it', async ({ page }) => {
  await openGettingStarted(page);
  await addCards(page, 'Review', 'Backed up card');
  await card(page, 'Backed up card').click();
  const dir = tmp();
  const file = path.join(dir, 'attached.md'); writeFileSync(file, '# attached');
  await page.locator('.pm-card-dialog input[type=file]').setInputFiles(file);
  await expect(page.locator('.pm-attachment', { hasText: 'attached.md' })).toBeVisible();
  await page.keyboard.press('Escape');
  await waitSaved(page);

  await page.goto('projects/settings');
  const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /full backup/ }).click()]);
  const backup = path.join(dir, download.suggestedFilename());
  await download.saveAs(backup);
  const json = JSON.parse(readFileSync(backup, 'utf8'));
  expect(json.format).toBe('sotolabs-projects');
  expect(json.scope).toBe('all');
  expect(json.files.map((f: any) => f.name)).toContain('attached.md');

  await page.getByRole('button', { name: /Delete all project data/ }).click();
  await expect(page.locator('#pm-confirm-ok')).toBeDisabled();
  await confirm(page, 'DELETE');
  await expect(page.getByRole('heading', { name: 'Boards', level: 1 })).toBeVisible();
  await page.goto('projects/settings');
  await expect(page.locator('.pm-dl')).toContainText('1 board');

  await page.locator('#import input[type=file]').setInputFiles(backup);
  await expect(page.locator('.pm-import-preview')).toContainText('Full backup');
  await page.getByRole('checkbox', { name: /Download a backup of my current data/ }).uncheck();
  await page.getByRole('button', { name: /Replace all my data/ }).click();
  await confirm(page, 'REPLACE');
  await expect(page.locator('.pm-tile', { hasText: 'Getting Started' }).first()).toBeVisible();
  await page.reload();
  await page.locator('.pm-tile', { hasText: 'Getting Started' }).first().click();
  await card(page, 'Backed up card').click();
  await page.locator('.pm-attachment', { hasText: 'attached.md' }).getByRole('button', { name: 'Preview' }).click();
  await expect(page.locator('.pm-preview-text')).toHaveText('# attached');
});

test('Trello import shows a preview, imports as a copy and neutralises HTML', async ({ page }) => {
  await openProjects(page, 'projects/settings');
  await page.locator('#import input[type=file]').setInputFiles(path.join(fixtures, 'trello-board.json'));
  const preview = page.locator('.pm-import-preview');
  await expect(preview).toContainText('Trello board export');
  await expect(preview).toContainText('Trello Launch Plan');
  await page.getByRole('button', { name: 'Import as copies' }).click();
  await expect(list(page, 'Ideas')).toBeVisible();
  expect(await titles(page, 'Ideas')).toEqual(['Write announcement']);
  await expect(card(page, 'Write announcement')).toContainText('Urgent');
  await expect(card(page, 'Write announcement')).toContainText('1/2');
  expect(await page.evaluate(() => (window as any).__xss)).toBeUndefined();
  await card(page, '<img src=x onerror=window.__xss=1>').click();
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => (window as any).__xss)).toBeUndefined();
  // The archived Trello card is imported archived.
  await page.keyboard.press('Escape');
  await waitSaved(page);
  await page.goto('projects/archive');
  await expect(page.locator('.pm-archive-list')).toContainText('Old archived idea', { timeout: 60_000 });
});

test('invalid files are rejected without touching data', async ({ page }) => {
  await openProjects(page, 'projects/settings');
  const dir = tmp();
  const bad = path.join(dir, 'bad.json'); writeFileSync(bad, '{ not json');
  await page.locator('#import input[type=file]').setInputFiles(bad);
  await expect(page.locator('.pm-import-preview .pm-error-text').first()).toBeVisible();
  await expect(page.getByRole('button', { name: 'Import as copies' })).toHaveCount(0);
  await expect(page.locator('.pm-dl')).toContainText('1 board');
});

test('board JSON export re-imports as a copy; CSV export and import round-trip', async ({ page }) => {
  await openGettingStarted(page);
  const dir = tmp();
  const [json] = await Promise.all([page.waitForEvent('download'), boardMenu(page, 'Export board (JSON)')]);
  const jsonPath = path.join(dir, json.suggestedFilename()); await json.saveAs(jsonPath);
  const [csv] = await Promise.all([page.waitForEvent('download'), boardMenu(page, 'Export cards (CSV)')]);
  const csvPath = path.join(dir, csv.suggestedFilename()); await csv.saveAs(csvPath);
  const csvText = readFileSync(csvPath, 'utf8');
  expect(csvText.split('\n')[0]).toMatch(/Title/);
  expect(csvText).toContain('Set up my first project');

  await boardMenu(page, 'Import cards from CSV');
  writeFileSync(path.join(dir, 'new.csv'), 'Title,List,Labels,Priority,Due date\nImported from CSV,Review,Bug,High,2026-12-30\n');
  await page.locator('.pm-modal input[type=file]').setInputFiles(path.join(dir, 'new.csv'));
  await expect(page.locator('.pm-modal')).toContainText('Imported from CSV');
  await page.locator('.pm-modal-foot').getByRole('button', { name: /Import/ }).click();
  await expect(card(page, 'Imported from CSV')).toContainText('Bug');
  expect(await titles(page, 'Review')).toContain('Imported from CSV');

  await page.goto('projects/settings');
  await page.locator('#import input[type=file]').setInputFiles(jsonPath);
  await expect(page.locator('.pm-import-preview')).toContainText('Board export');
  await page.getByRole('button', { name: 'Import as copies' }).click();
  await expect(page).toHaveURL(/projects\/b\//);
  await page.goto('projects');
  await expect(page.locator('.pm-sidebar').getByText('Getting Started')).toHaveCount(4, { timeout: 60_000 }) // starred + in the workspace, for both boards;
});

test('changes made in another tab appear without reloading', async ({ page, context }) => {
  await openGettingStarted(page);
  const url = page.url();
  const other = await context.newPage();
  await other.goto(url);
  await expect(list(other, 'Review')).toBeVisible({ timeout: 60_000 });
  await addCards(page, 'Review', 'From tab one');
  await waitSaved(page);
  await expect(list(other, 'Review').locator('.pm-card-title-text', { hasText: 'From tab one' })).toBeVisible();
  await addCards(other, 'Review', 'From tab two');
  await waitSaved(other);
  await expect(list(page, 'Review').locator('.pm-card-title-text', { hasText: 'From tab two' })).toBeVisible();
});
