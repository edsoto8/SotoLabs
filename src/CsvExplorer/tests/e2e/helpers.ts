import { expect, type Page } from '@playwright/test';
import { readFile } from 'node:fs/promises';
import type { Download } from '@playwright/test';

export async function openSample(page: Page, id: 'sales' | 'employees' | 'messy') {
  await page.goto('./');
  await page.click(`[data-sample="${id}"]`);
  await expect(page.locator('.grid')).toBeVisible();
}

export async function pasteData(page: Page, text: string) {
  await page.goto('./');
  await page.fill('#paste-input', text);
  await page.getByRole('button', { name: 'Load pasted data' }).click();
  await expect(page.locator('.grid')).toBeVisible();
}

export async function rowCount(page: Page) {
  return (await page.getByTestId('row-count').innerText()).trim();
}

export async function downloadText(download: Download): Promise<string> {
  const path = await download.path();
  return readFile(path!, 'utf8');
}

export async function gridCellTexts(page: Page, column: number, limit = 5): Promise<string[]> {
  const texts: string[] = [];
  const rows = page.locator('.grid-body .grid-row');
  const n = Math.min(await rows.count(), limit);
  for (let i = 0; i < n; i++) texts.push((await rows.nth(i).locator('.gcell:not(.rownum)').nth(column).innerText()).trim());
  return texts;
}
