import { test, expect } from '@playwright/test';
import { openProjects, list, waitSaved } from './helpers';
import path from 'node:path';
import { writeFileSync, mkdtempSync, mkdirSync } from 'node:fs';
import os from 'node:os';
import { fileURLToPath } from 'node:url';

// Builds a full backup with 20 workspaces, 100 boards and one board with 30 lists and 1,000 cards.
function bigBackup(): string {
  const now = new Date().toISOString();
  let n = 0;
  const id = (p: string) => `${p}${(n++).toString(36).padStart(8, '0')}`;
  const workspaces: any[] = [], boards: any[] = [], lists: any[] = [], cards: any[] = [];
  const labels = ['red', 'green', 'blue', 'purple', 'orange', 'yellow'].map((color, i) => ({ id: `lab${i}`, name: `Label ${i}`, color }));
  for (let w = 0; w < 20; w++) {
    const ws = { id: id('w'), name: `Workspace ${w + 1}`, description: '', icon: '📁', color: 'blue', position: (w + 1) * 1024, isArchived: false, createdAt: now, updatedAt: now };
    workspaces.push(ws);
    for (let b = 0; b < 5; b++) {
      const big = w === 0 && b === 0;
      const board = { id: id('b'), workspaceId: ws.id, name: big ? 'Big board' : `Board ${w + 1}.${b + 1}`, description: '', backgroundColor: 'blue', isFavorite: big,
        position: (b + 1) * 1024, isArchived: false, nextCardNumber: 1, labels, customFields: [], rules: [], settings: { defaultView: 'Kanban', showCardBadges: true, dueSoonDays: 2 }, createdAt: now, updatedAt: now };
      boards.push(board);
      const listCount = big ? 30 : 5;
      const boardLists = [];
      for (let l = 0; l < listCount; l++) {
        const list = { id: id('l'), boardId: board.id, name: `List ${l + 1}`, position: (l + 1) * 1024, isCollapsed: false, isArchived: false, createdAt: now, updatedAt: now };
        lists.push(list); boardLists.push(list);
      }
      const cardCount = big ? 1000 : 4;
      for (let c = 0; c < cardCount; c++) {
        const list = boardLists[c % boardLists.length];
        const day = String(1 + (c % 28)).padStart(2, '0');
        cards.push({ id: id('c'), boardId: board.id, listId: list.id, number: board.nextCardNumber++, title: `Card ${c + 1} ${c % 7 === 0 ? 'zebra' : 'task'}`,
          description: c % 5 === 0 ? 'Some **markdown** description' : '', labelIds: [labels[c % labels.length].id], priority: ['None', 'Low', 'Medium', 'High', 'Critical'][c % 5],
          dueDate: c % 3 === 0 ? `2026-12-${day}` : null, startDate: c % 6 === 0 ? `2026-11-${day}` : null, isComplete: c % 10 === 0,
          checklists: c % 4 === 0 ? [{ id: id('k'), title: 'Checklist', hideCompleted: false, items: [{ id: id('i'), text: 'One', isComplete: true }, { id: id('i'), text: 'Two', isComplete: false }] }] : [],
          attachments: [], comments: [], customFieldValues: {}, position: (Math.floor(c / boardLists.length) + 1) * 1024, isArchived: false, automationMarks: [], createdAt: now, updatedAt: now });
      }
    }
  }
  return JSON.stringify({ format: 'sotolabs-projects', schemaVersion: 1, exportedAt: now, scope: 'all', workspaces, boards, lists, cards, activity: [], templates: [], settings: { maxAttachmentBytes: 10485760, undoDepth: 50 } });
}

test('@perf 20 workspaces, 100 boards, 30 lists and 1,000 cards on one board', async ({ page }) => {
  test.setTimeout(300_000);
  const dir = mkdtempSync(path.join(os.tmpdir(), 'pm-perf-'));
  const file = path.join(dir, 'big.json');
  writeFileSync(file, bigBackup());
  const results: Record<string, number> = {};
  const time = async (name: string, fn: () => Promise<unknown>) => { const t = Date.now(); await fn(); results[name] = Date.now() - t; };

  await openProjects(page, 'projects/settings');
  await time('import preview (100 boards, 1,400 cards)', async () => {
    await page.locator('#import input[type=file]').setInputFiles(file);
    await expect(page.locator('.pm-import-preview')).toContainText('Full backup', { timeout: 60_000 });
  });
  await page.getByRole('checkbox', { name: /Download a backup of my current data/ }).uncheck();
  await time('replace all + save to IndexedDB', async () => {
    await page.getByRole('button', { name: /Replace all my data/ }).click();
    await page.locator('#pm-confirm-text').fill('REPLACE');
    await page.locator('#pm-confirm-ok').click();
    await expect(page.getByRole('heading', { name: 'Boards', level: 1 })).toBeVisible({ timeout: 60_000 });
    await waitSaved(page);
  });
  await time('reload app with all data', async () => {
    await page.reload();
    await expect(page.locator('.pm-tile', { hasText: 'Big board' }).first()).toBeVisible({ timeout: 60_000 });
  });
  await time('open board with 1,000 cards', async () => {
    await page.locator('.pm-tile', { hasText: 'Big board' }).first().click();
    await expect(list(page, 'List 30')).toBeAttached({ timeout: 60_000 });
  });
  const firstCard = list(page, 'List 1').locator('.pm-card').first();
  {
    // Pick the card up and hover the target, then time only the drop: from releasing the button to the moved card showing.
    const a = (await firstCard.boundingBox())!;
    const b = (await list(page, 'List 2').locator('.pm-card').first().boundingBox())!;
    await page.mouse.move(a.x + a.width / 2, a.y + a.height / 2);
    await page.mouse.down();
    await page.mouse.move(a.x + a.width / 2 + 8, a.y + a.height / 2 + 8, { steps: 4 });
    await page.mouse.move(b.x + b.width / 2, b.y + 4, { steps: 20 });
    await page.waitForTimeout(100);
    await time('drop a card on the next list', async () => {
      await page.mouse.up();
      await expect(list(page, 'List 2').locator('.pm-card-title-text').first()).toHaveText('Card 1 zebra');
    });
  }
  await time('open card dialog', async () => {
    await list(page, 'List 2').locator('.pm-card').first().click();
    await expect(page.locator('.pm-card-dialog')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(page.locator('.pm-card-dialog')).toHaveCount(0);
  });
  await page.keyboard.press('f');
  await time('keyword filter (type a word until 1,000 cards are filtered)', async () => {
    await page.locator('#pm-filter-keyword').fill('zebra');
    await expect(page.getByText(/143 of 1000 cards match/)).toBeVisible({ timeout: 30_000 });
  });
  await time('clear filters', async () => {
    await page.getByRole('button', { name: 'Clear all filters' }).click();
    await expect(page.getByText(/cards match/)).toHaveCount(0);
  });
  await page.keyboard.press('Escape');
  await time('global search', async () => {
    await page.keyboard.press('/');
    await page.keyboard.type('Card 999');
    await expect(page.locator('#pm-search-results')).toContainText('Card 999', { timeout: 30_000 });
    await page.keyboard.press('Escape');
  });
  for (const v of ['Table', 'Calendar', 'Dashboard', 'Timeline']) {
    await time(`switch to ${v} view`, async () => {
      await page.locator('.pm-views').getByRole('tab', { name: v, exact: true }).click();
      await expect(page.locator('.pm-view')).toBeVisible({ timeout: 30_000 });
    });
  }
  await time('switch back to Board view', async () => {
    await page.locator('.pm-views').getByRole('tab', { name: 'Board', exact: true }).click();
    await expect(list(page, 'List 30')).toBeAttached({ timeout: 30_000 });
  });
  await time('undo the move', async () => {
    await page.keyboard.press('Control+z');
    await expect(list(page, 'List 1').locator('.pm-card-title-text').first()).toHaveText('Card 1 zebra');
  });
  console.log('PERF RESULTS (ms)\n' + JSON.stringify(results, null, 2));
  const outDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../test-results');
  mkdirSync(outDir, { recursive: true });
  writeFileSync(path.join(outDir, 'performance.json'), JSON.stringify(results, null, 2));
  for (const [name, ms] of Object.entries(results)) expect(ms, name).toBeLessThan(30_000);
});
