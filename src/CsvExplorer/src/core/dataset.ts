import { buildColumn } from './inference';
import { formatDate, formatNumber } from './format';
import type { CellValue, Column, DataType, Dataset } from './types';

/** Dataset store helpers: lookups, typed access, building datasets from computed values. */

export function findColumn(dataset: Dataset, id: string): Column | undefined {
  return dataset.columns.find(c => c.id === id);
}

export function columnByName(dataset: Dataset, name: string): Column | undefined {
  const lower = name.toLowerCase();
  return dataset.columns.find(c => c.name.toLowerCase() === lower);
}

let columnSerial = 0;

/**
 * A column id for a column created by a transformation. Ids are never reused in
 * a session: if a removed column's id came back, filters, sorts and layout kept
 * for that id (e.g. after Reset) would silently apply to a different column.
 */
export function newColumnId(dataset: Dataset, used: Set<string> = new Set()): string {
  const taken = new Set([...dataset.columns.map(c => c.id), ...used]);
  let id = `n${++columnSerial}`;
  while (taken.has(id)) id = `n${++columnSerial}`;
  return id;
}

/** A column name that is not used by the dataset yet. */
export function uniqueColumnName(dataset: Dataset, wanted: string): string {
  const taken = new Set(dataset.columns.map(c => c.name.toLowerCase()));
  const base = wanted.trim() || 'Column';
  let name = base;
  let n = 2;
  while (taken.has(name.toLowerCase())) name = `${base} (${n++})`;
  return name;
}

/** Typed value of a cell: number, boolean, Date, string or null. */
export function cellValue(column: Column, row: number): CellValue {
  if (column.nulls[row]) return null;
  if (column.num === null) return column.raw[row];
  const v = column.num[row];
  if (Number.isNaN(v)) return column.raw[row]; // unparseable value: keep the text
  switch (column.type) {
    case 'number':
      return v;
    case 'boolean':
      return v === 1;
    case 'date':
      return new Date(v);
    default:
      return column.raw[row];
  }
}

/** JSON-friendly value: numbers and booleans typed, dates as their original text. */
export function jsonValue(column: Column, row: number): string | number | boolean | null {
  if (column.nulls[row]) return null;
  if (column.num === null || column.type === 'date') return column.raw[row];
  const v = column.num[row];
  if (Number.isNaN(v)) return column.raw[row];
  return column.type === 'boolean' ? v === 1 : v;
}

export function valueToText(value: CellValue): string {
  if (value === null) return '';
  if (typeof value === 'number') return formatNumber(value);
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  if (value instanceof Date) return formatDate(value.getTime());
  return value;
}

/**
 * Builds a column from computed values (aggregations, SQL results, expressions).
 * Uniform JS types map straight to a column type; strings go through inference.
 */
export function columnFromValues(id: string, name: string, values: readonly CellValue[], type?: DataType): Column {
  let kind: DataType | 'string' | 'mixed' | null = null;
  for (const v of values) {
    if (v === null) continue;
    const k: DataType | 'string' =
      typeof v === 'number' ? 'number' : typeof v === 'boolean' ? 'boolean' : v instanceof Date ? 'date' : 'string';
    if (kind === null) kind = k;
    else if (kind !== k) {
      kind = 'mixed';
      break;
    }
  }

  const raw = values.map(valueToText);
  const nulls = new Uint8Array(values.length);
  values.forEach((v, i) => {
    if (v === null || (typeof v === 'number' && Number.isNaN(v))) nulls[i] = 1;
  });

  if (type) return buildColumn(id, name, raw, { type, nulls });
  if (kind === 'number' || kind === 'boolean' || kind === 'date') {
    return buildColumn(id, name, raw, { type: kind, detectedType: kind, nulls, dateOrder: 'YMD' });
  }
  if (kind === 'mixed') return buildColumn(id, name, raw, { type: 'text', detectedType: 'text', nulls });
  return buildColumn(id, name, raw, { nulls });
}

/** Builds a dataset from row-major computed values. */
export function datasetFromRows(
  name: string,
  columnNames: readonly string[],
  rows: readonly (readonly CellValue[])[],
  types?: readonly (DataType | undefined)[],
): Dataset {
  const columns = columnNames.map((columnName, c) =>
    columnFromValues(`c${c}`, columnName, rows.map(r => r[c] ?? null), types?.[c]),
  );
  return { name, columns, rowCount: rows.length };
}

/** New dataset containing only the given rows (in that order). */
export function takeRows(dataset: Dataset, rows: ArrayLike<number>): Dataset {
  const n = rows.length;
  const columns = dataset.columns.map(column => {
    const raw = new Array<string>(n);
    const nulls = new Uint8Array(n);
    const num = column.num ? new Float64Array(n) : null;
    for (let i = 0; i < n; i++) {
      const r = rows[i];
      raw[i] = column.raw[r];
      nulls[i] = column.nulls[r];
      if (num) num[i] = column.num![r];
    }
    return { ...column, raw, nulls, num, invalid: countInvalid(nulls, num) };
  });
  return { ...dataset, columns, rowCount: n };
}

function countInvalid(nulls: Uint8Array, num: Float64Array | null): number {
  if (!num) return 0;
  let invalid = 0;
  for (let i = 0; i < num.length; i++) if (!nulls[i] && Number.isNaN(num[i])) invalid++;
  return invalid;
}

export function allRows(rowCount: number): Uint32Array {
  const rows = new Uint32Array(rowCount);
  for (let i = 0; i < rowCount; i++) rows[i] = i;
  return rows;
}

export function countMissing(dataset: Dataset): number {
  let missing = 0;
  for (const column of dataset.columns) {
    const nulls = column.nulls;
    for (let i = 0; i < nulls.length; i++) missing += nulls[i];
  }
  return missing;
}

const SEP = '\u0001';
const NULL_MARK = '\u0000';

/** Identity of a row's contents, used to find duplicates. */
export function rowKey(columns: readonly Column[], row: number): string {
  let key = '';
  for (let c = 0; c < columns.length; c++) {
    const column = columns[c];
    key += (column.nulls[row] ? NULL_MARK : column.raw[row]) + SEP;
  }
  return key;
}

/** Number of rows that repeat an earlier row exactly. */
export function countDuplicateRows(dataset: Dataset, rows?: ArrayLike<number>): number {
  const seen = new Set<string>();
  let duplicates = 0;
  const n = rows ? rows.length : dataset.rowCount;
  for (let i = 0; i < n; i++) {
    const key = rowKey(dataset.columns, rows ? rows[i] : i);
    if (seen.has(key)) duplicates++;
    else seen.add(key);
  }
  return duplicates;
}

/** Approximate in-memory size of the data as text (UTF-16) plus typed arrays. */
export function estimateSize(dataset: Dataset): number {
  let bytes = 0;
  for (const column of dataset.columns) {
    for (let i = 0; i < column.raw.length; i++) bytes += column.raw[i].length * 2;
    bytes += column.nulls.byteLength + (column.num?.byteLength ?? 0);
  }
  return bytes;
}

/** Size the data would have as CSV text, in bytes (ASCII approximation). */
export function estimateCsvSize(dataset: Dataset): number {
  let bytes = 0;
  for (const column of dataset.columns) {
    bytes += column.name.length + 1;
    for (let i = 0; i < column.raw.length; i++) bytes += column.raw[i].length + 1;
  }
  return bytes;
}
