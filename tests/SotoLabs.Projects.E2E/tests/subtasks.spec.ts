import { test, expect } from '@playwright/test';
import { openGettingStarted, list, addCards, card, waitSaved } from './helpers';

test.beforeEach(async ({ page }) => { await openGettingStarted(page); });

test('subtasks: add, set status, edit notes, reorder, convert a comment; persists after reload', async ({ page }) => {
  await addCards(page, 'Review', 'Ticket 42');
  await card(page, 'Ticket 42').click();
  const dialog = page.locator('.pm-card-dialog');
  await expect(dialog).toBeVisible();

  // The side button focuses the composer; Enter adds and keeps focus for the next one.
  await dialog.getByRole('button', { name: 'Subtask', exact: true }).click();
  const composer = dialog.locator('textarea[aria-label="New subtask"]');
  await expect(composer).toBeFocused();
  await composer.fill('Write migration'); await composer.press('Enter');
  await composer.fill('Update API'); await composer.press('Enter');
  await composer.fill('Deploy'); await composer.press('Enter');
  await expect(composer).toHaveValue('');
  const rows = dialog.locator('.pm-subtask');
  await expect(rows).toHaveCount(3);
  await expect(dialog.locator('.pm-subtasks-summary')).toHaveText('0 of 3 done');

  // Status: in progress, then done via the checkbox.
  await rows.nth(1).locator('select.pm-subtask-status').selectOption('InProgress');
  await expect(rows.nth(1)).toHaveClass(/pm-subtask-progress/);
  await rows.nth(0).locator('input[type=checkbox]').check();
  await expect(rows.nth(0)).toHaveClass(/pm-subtask-done/);
  await expect(dialog.locator('.pm-subtasks-summary')).toHaveText('1 of 3 done · 1 in progress');

  // Notes.
  await rows.nth(2).locator('.pm-subtask-title').click();
  await dialog.locator('textarea[aria-label="Subtask notes"]').fill('Run the **canary** first.');
  await dialog.locator('textarea[aria-label="Subtask notes"]').press('Control+Enter');
  await expect(rows.nth(2).locator('.pm-subtask-notes strong')).toHaveText('canary');

  // Drag "Deploy" above "Write migration".
  const grip = rows.nth(2).locator('.pm-grip');
  const target = await rows.nth(0).boundingBox();
  const from = await grip.boundingBox();
  await page.mouse.move(from!.x + from!.width / 2, from!.y + from!.height / 2);
  await page.mouse.down();
  await page.mouse.move(from!.x + 4, from!.y - 10, { steps: 4 });
  await page.mouse.move(target!.x + 40, target!.y + 4, { steps: 8 });
  await page.mouse.up();
  await expect(dialog.locator('.pm-subtask-title')).toHaveText([/Deploy/, /Write migration/, /Update API/]);

  // A comment written as a list becomes subtasks.
  await dialog.locator('textarea[aria-label="New comment"]').fill('- Backfill data\n- [x] Notify support');
  await dialog.getByRole('button', { name: 'Save comment' }).click();
  await dialog.locator('.pm-comment').getByRole('button', { name: 'Convert to subtasks' }).click();
  await expect(rows).toHaveCount(5);
  await expect(dialog.locator('.pm-comment')).toHaveCount(0);
  await expect(dialog.locator('.pm-subtasks-summary')).toHaveText('2 of 5 done · 1 in progress');

  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  const badge = card(page, 'Ticket 42').locator('.pm-badge[title^="Subtasks"]');
  await expect(badge).toContainText('2/5');

  await waitSaved(page);
  await page.reload();
  await expect(list(page, 'Review')).toBeVisible({ timeout: 60_000 });
  await expect(card(page, 'Ticket 42').locator('.pm-badge[title^="Subtasks"]')).toContainText('2/5');
  await card(page, 'Ticket 42').click();
  await expect(page.locator('.pm-card-dialog .pm-subtask-title')).toHaveText([/Deploy/, /Write migration/, /Update API/, /Backfill data/, /Notify support/]);
});
