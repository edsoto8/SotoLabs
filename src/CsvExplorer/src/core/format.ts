import type { Column, DataType } from './types';

/** Formatting helpers shared by the UI and the engines. */

export function formatCount(n: number): string {
  return n.toLocaleString('en-US');
}

/** Compact, round-trippable number text: integers as-is, others to 12 significant digits. */
export function formatNumber(value: number): string {
  if (!Number.isFinite(value)) return Number.isNaN(value) ? '' : String(value);
  if (Number.isInteger(value)) return String(value);
  return String(Number(value.toPrecision(12)));
}

/** Number with thousands separators and at most `digits` decimals, for display. */
export function formatStat(value: number, digits = 4): string {
  if (!Number.isFinite(value)) return '–';
  return value.toLocaleString('en-US', { maximumFractionDigits: digits });
}

/** ISO date, with the time only when it is not midnight UTC. */
export function formatDate(ms: number): string {
  if (!Number.isFinite(ms)) return '';
  const iso = new Date(ms).toISOString();
  if (iso.endsWith('T00:00:00.000Z')) return iso.slice(0, 10);
  return iso.endsWith('.000Z') ? iso.slice(0, 19).replace('T', ' ') : iso.slice(0, 23).replace('T', ' ');
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  const units = ['KB', 'MB', 'GB'];
  let value = bytes / 1024;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${value.toFixed(value < 10 ? 1 : 0)} ${units[unit]}`;
}

export function formatDuration(ms: number): string {
  if (ms < 1) return '<1 ms';
  if (ms < 1000) return `${Math.round(ms)} ms`;
  return `${(ms / 1000).toFixed(ms < 10_000 ? 2 : 1)} s`;
}

export function formatPercent(part: number, whole: number): string {
  if (whole === 0) return '0%';
  const pct = (part / whole) * 100;
  return `${pct < 0.1 && pct > 0 ? '<0.1' : pct.toFixed(pct < 10 ? 1 : 0)}%`;
}

export const TYPE_LABELS: Record<DataType, string> = {
  text: 'Text',
  number: 'Number',
  date: 'Date',
  boolean: 'Boolean',
};

/** Short badge text for a type, as shown in headers. */
export const TYPE_BADGES: Record<DataType, string> = {
  text: 'Abc',
  number: '123',
  date: 'Date',
  boolean: 'T/F',
};

/** Canonical text of a typed value (used when a column's values are computed). */
export function canonicalText(column: Column, row: number): string {
  if (column.nulls[row]) return '';
  if (column.num === null) return column.raw[row];
  const v = column.num[row];
  if (Number.isNaN(v)) return column.raw[row];
  switch (column.type) {
    case 'number':
      return formatNumber(v);
    case 'date':
      return formatDate(v);
    case 'boolean':
      return v ? 'true' : 'false';
    default:
      return column.raw[row];
  }
}
