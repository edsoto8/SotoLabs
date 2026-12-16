import { test, expect } from '@playwright/test';
import { openProjects, list, titles } from './helpers';

test('SotoLabs home lists the Projects app and the nav menu links to it', async ({ page }) => {
  await page.goto('./');
  const tile = page.locator('a.app-card', { hasText: 'Projects' });
  await expect(tile).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('nav a.nav-link', { hasText: 'Projects' })).toHaveAttribute('href', 'projects');
  await tile.click();
  await expect(page).toHaveURL(/\/SotoLabs\/projects$/);
  await expect(page.getByRole('heading', { name: 'Boards', level: 1 })).toBeVisible({ timeout: 60_000 });
});

test('first run creates a Personal workspace with a starred Getting Started board', async ({ page }) => {
  await openProjects(page);
  await expect(page.locator('.pm-sidebar')).toContainText('Personal');
  await expect(page.locator('.pm-tile', { hasText: 'Getting Started' }).first()).toBeVisible();
  await page.locator('.pm-tile', { hasText: 'Getting Started' }).first().click();
  for (const name of ['Backlog', 'To Do', 'In Progress', 'Review', 'Done']) await expect(list(page, name)).toBeVisible();
  expect((await titles(page, 'Backlog')).length).toBeGreaterThan(0);
});

test('deep links work on reload under the GitHub Pages base path', async ({ page }) => {
  await openProjects(page);
  await page.locator('.pm-tile', { hasText: 'Getting Started' }).first().click();
  await expect(page).toHaveURL(/\/projects\/b\//);
  const url = page.url();
  await page.reload();
  await expect(list(page, 'Backlog')).toBeVisible({ timeout: 60_000 });
  expect(page.url()).toBe(url);
  // Settings and archive also load directly.
  await page.goto('projects/settings');
  await expect(page.getByRole('heading', { name: /Settings/ })).toBeVisible({ timeout: 60_000 });
  await page.goto('projects/archive');
  await expect(page.getByRole('heading', { name: /Archive/ })).toBeVisible({ timeout: 60_000 });
});

test('leaving the app restores the SotoLabs theme and layout', async ({ page }) => {
  await openProjects(page);
  await expect(page.locator('html')).toHaveAttribute('data-pm-theme', /light|dark/);
  await page.getByRole('link', { name: /SotoLabs/ }).first().click();
  await expect(page.locator('a.app-card').first()).toBeVisible();
  await expect(page.locator('html')).not.toHaveAttribute('data-pm-theme', /.*/);
});
