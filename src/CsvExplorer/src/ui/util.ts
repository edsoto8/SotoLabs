import { exportDataset, EXPORT_FORMATS, safeFileName, type ExportFormat, type ExportOptions } from '../core/export';
import type { Dataset } from '../core/types';
import { notify } from '../state/app';

/** Browser helpers: downloads, clipboard, keyboard targets. */

export function cx(...names: (string | false | null | undefined)[]): string {
  return names.filter(Boolean).join(' ');
}

export function download(filename: string, data: string | Uint8Array | Blob, mime: string) {
  const blob = data instanceof Blob ? data : new Blob([data as BlobPart], { type: mime });
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  a.rel = 'noopener';
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}

export async function copyText(text: string, what = 'Copied'): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
  } catch {
    // Fallback for browsers/iframes without the async clipboard API.
    const area = document.createElement('textarea');
    area.value = text;
    area.setAttribute('readonly', '');
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    const ok = document.execCommand('copy');
    area.remove();
    if (!ok) {
      notify('Copying is blocked by the browser. Try exporting instead.', 'error');
      return false;
    }
  }
  notify(what, 'success');
  return true;
}

/** True when keyboard input is going to a text field (so global shortcuts should not fire). */
export function isEditable(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  if (target.isContentEditable) return true;
  if (target.closest('.cm-editor')) return true;
  const tag = target.tagName;
  if (tag === 'TEXTAREA' || tag === 'SELECT') return true;
  if (tag === 'INPUT') {
    const type = (target as HTMLInputElement).type;
    return !['checkbox', 'radio', 'button', 'submit', 'range', 'color', 'file'].includes(type);
  }
  return false;
}

export const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform);
export const modKey = isMac ? '⌘' : 'Ctrl';

/** Exports a dataset to a file download or the clipboard. */
export function exportTo(
  dataset: Dataset,
  format: ExportFormat | 'clipboard',
  options: ExportOptions,
  baseName: string,
): void {
  const started = performance.now();
  if (format === 'clipboard') {
    const text = exportDataset(dataset, 'tsv', options) as string;
    void copyText(text, `Copied ${(options.rows?.length ?? dataset.rowCount).toLocaleString('en-US')} rows (tab-separated).`);
    return;
  }
  const info = EXPORT_FORMATS.find(f => f.format === format)!;
  const data = exportDataset(dataset, format, options);
  download(`${safeFileName(baseName)}.${info.extension}`, data, info.mime);
  const ms = performance.now() - started;
  notify(`Exported ${(options.rows?.length ?? dataset.rowCount).toLocaleString('en-US')} rows as ${info.label} in ${Math.round(ms)} ms.`, 'success');
}
