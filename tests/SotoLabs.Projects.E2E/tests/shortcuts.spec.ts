import { test, expect } from '@playwright/test';
import { openProjects, openGettingStarted, list, titles, card, confirm, waitSaved } from './helpers';

test('keyboard shortcuts: ?, /, F, N, Esc, undo and redo', async ({ page }) => {
  await openGettingStarted(page);
  await page.keyboard.press('?');
  await expect(page.getByRole('dialog', { name: 'Keyboard shortcuts' })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);

  await page.keyboard.press('/');
  await expect(page.locator('#pm-search-input')).toBeFocused();
  await page.keyboard.type('first project');
  await expect(page.locator('#pm-search-results')).toContainText('Set up my first project');
  await page.keyboard.press('Enter');
  await expect(page.locator('.pm-card-dialog #pm-card-title')).toHaveValue('Set up my first project');
  await page.keyboard.press('Escape');
  await expect(page.locator('.pm-card-dialog')).toHaveCount(0);

  await page.keyboard.press('f');
  await expect(page.locator('#pm-filter-keyword')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(page.locator('.pm-filter-panel')).toHaveCount(0);

  await card(page, 'Click a card to open its details').focus();
  await page.keyboard.press('n');
  const composer = page.locator('textarea[aria-label="New card title"]');
  await expect(composer).toBeFocused();
  await composer.fill('Made with N');
  await composer.press('Enter');
  await composer.press('Escape');
  expect(await titles(page, 'Backlog')).toContain('Made with N');

  await page.keyboard.press('Control+z');
  await expect(card(page, 'Made with N')).toHaveCount(0);
  await page.keyboard.press('Control+Shift+z');
  await expect(card(page, 'Made with N')).toHaveCount(1);
});

test('filters: labels, due dates and keyword combine; filter count shows', async ({ page }) => {
  await openGettingStarted(page);
  await page.keyboard.press('f');
  const panel = page.locator('.pm-filter-panel');
  await panel.locator('label', { hasText: 'Documentation' }).first().click();
  await expect(page.locator('.pm-card:not(.pm-drag-ghost)')).toHaveCount(2);
  await page.locator('#pm-filter-keyword').fill('views');
  await expect(page.locator('.pm-card:not(.pm-drag-ghost)')).toHaveCount(1);
  await expect(page.getByRole('button', { name: 'Filter cards' })).toContainText('2');
  await page.getByRole('button', { name: 'Clear all filters' }).click();
  await expect(page.locator('.pm-card:not(.pm-drag-ghost)')).toHaveCount(7);
});

test('workspaces and boards: create from every built-in template, star, archive and delete', async ({ page }) => {
  await openProjects(page);
  await page.getByRole('button', { name: 'Create' }).first().click();
  await page.locator('.pm-popover').getByText('Workspace').click();
  await page.locator('#pm-ws-name').fill('Templates test');
  await page.locator('.pm-modal').getByRole('button', { name: /Create/ }).click();
  await expect(page.getByRole('heading', { name: 'Templates test' })).toBeVisible();

  const templates: [string, string][] = [
    ['Software Development', 'Ready for Development'], ['Personal Task Management', 'Inbox'], ['Project Management', 'Blocked'],
    ['Learning Roadmap', 'Mastered'], ['Weekly Planning', 'Weekend'], ['Bug Tracking', 'Triaged'],
  ];
  for (const [template, someList] of templates) {
    await page.locator('.pm-sidebar').getByRole('link', { name: 'Boards', exact: true }).click();
    await page.getByRole('button', { name: 'Create board' }).first().click();
    await page.locator('#pm-board-name').fill(template + ' board');
    await page.locator('#pm-board-ws').selectOption({ label: 'Templates test' });
    await page.getByRole('radio', { name: new RegExp(template) }).click();
    await page.getByRole('button', { name: 'Create board' }).last().click();
    await expect(list(page, someList)).toBeVisible();
  }
  // Software board has custom fields
  await page.locator('.pm-sidebar').getByText('Software Development board').click();
  await page.locator('section.pm-list').first().getByRole('button', { name: 'Add a card' }).click();
  await page.locator('textarea[aria-label="New card title"]').fill('Story');
  await page.locator('textarea[aria-label="New card title"]').press('Enter');
  await page.keyboard.press('Escape');
  await card(page, 'Story').click();
  await expect(page.locator('.pm-card-dialog')).toContainText('Story points');
  await page.keyboard.press('Escape');

  await page.getByRole('button', { name: 'Star board' }).click();
  await expect(page.locator('.pm-sidebar')).toContainText('Starred');
  await page.locator('.pm-board-toolbar .pm-menu-wrap').last().locator('button').first().click();
  await page.locator('.pm-popover').getByText('Archive board').click();
  await waitSaved(page);
  await page.goto('projects/archive');
  await page.getByRole('tab', { name: /Boards/ }).click();
  const row = page.locator('.pm-archive-list li', { hasText: 'Software Development board' });
  await row.getByRole('button', { name: 'Delete' }).click();
  await expect(page.locator('#pm-confirm-ok')).toBeDisabled();
  await confirm(page, 'Software Development board');
  await expect(row).toHaveCount(0);
});
