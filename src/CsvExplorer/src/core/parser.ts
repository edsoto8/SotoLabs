import Papa from 'papaparse';
import { buildColumn, inferType, computeNulls, parseNumber, parseDate } from './inference';
import type { Dataset, Column } from './types';

/** CSV parser: delimiter + header detection on top of PapaParse's RFC 4180 tokenizer. */

export type Delimiter = ',' | '\t' | ';' | '|';
export const DELIMITERS: readonly Delimiter[] = ['\t', ',', ';', '|'];
export const DELIMITER_LABELS: Record<Delimiter, string> = {
  ',': 'Comma',
  '\t': 'Tab',
  ';': 'Semicolon',
  '|': 'Pipe',
};

export interface ParseOptions {
  delimiter?: 'auto' | Delimiter;
  header?: 'auto' | 'yes' | 'no';
  name?: string;
}

export interface ParseResult {
  dataset: Dataset;
  delimiter: Delimiter;
  hasHeader: boolean;
  /** Human-readable problems found while parsing (capped). */
  warnings: string[];
  /** Rows whose field count differs from the expected column count. */
  malformedRows: number;
}

const MAX_WARNINGS = 20;

export function stripBom(text: string): string {
  return text.charCodeAt(0) === 0xfeff ? text.slice(1) : text;
}

/**
 * Picks the delimiter that splits the first lines into the most consistent number
 * of fields (quote-aware, so commas inside quoted values don't count).
 */
export function detectDelimiter(text: string): Delimiter {
  const sample = text.slice(0, 64 * 1024);
  let best: Delimiter = ',';
  let bestScore = -1;

  for (const delimiter of DELIMITERS) {
    const result = Papa.parse<string[]>(sample, { delimiter, preview: 50, skipEmptyLines: true });
    const rows = result.data.slice(0, sample.length === text.length ? undefined : -1); // last line may be cut off
    if (rows.length === 0) continue;

    const counts = new Map<number, number>();
    for (const row of rows) counts.set(row.length, (counts.get(row.length) ?? 0) + 1);
    let modal = 1;
    let modalRows = 0;
    for (const [fields, n] of counts) {
      if (n > modalRows || (n === modalRows && fields > modal)) {
        modal = fields;
        modalRows = n;
      }
    }
    if (modal < 2) continue;

    // Consistency matters most; more fields breaks ties between consistent candidates.
    const score = (modalRows / rows.length) * 1000 + Math.min(modal, 999) / 1000;
    if (score > bestScore) {
      bestScore = score;
      best = delimiter;
    }
  }
  return best;
}

function looksTyped(value: string): boolean {
  return !Number.isNaN(parseNumber(value)) || !Number.isNaN(parseDate(value, 'MDY'));
}

/**
 * Decides whether the first row holds column names: a header row has non-empty,
 * distinct, non-numeric cells, and usually sits above typed data or values that
 * differ from the rest of its column.
 */
export function detectHeader(rows: readonly (readonly string[])[]): boolean {
  if (rows.length === 0) return false;
  const first = rows[0].map(v => v.trim());
  if (first.some((v, i) => v === '' && i > 0)) return false;
  if (first.some(v => v !== '' && looksTyped(v))) return false;
  const lowered = first.map(v => v.toLowerCase());
  if (new Set(lowered).size !== lowered.length) return false;
  if (rows.length === 1) return true;

  const body = rows.slice(1, 201);
  let textColumns = 0;
  let repeated = 0;
  for (let c = 0; c < first.length; c++) {
    const values = body.map(r => r[c] ?? '');
    const nulls = computeNulls(values);
    const { type } = inferType(values, nulls);
    if (type !== 'text') return true; // a name above typed values
    textColumns++;
    if (values.some(v => v.trim().toLowerCase() === lowered[c])) repeated++;
  }
  // All-text data: treat as a header unless its values also occur in the data.
  return textColumns > 0 && repeated === 0;
}

export function uniqueNames(names: readonly string[]): string[] {
  const used = new Set<string>();
  return names.map((name, i) => {
    let base = name.trim().replace(/\s+/g, ' ');
    if (base === '') base = `Column ${i + 1}`;
    let candidate = base;
    let n = 2;
    while (used.has(candidate.toLowerCase())) candidate = `${base} (${n++})`;
    used.add(candidate.toLowerCase());
    return candidate;
  });
}

const isBlankLine = (row: string[]) => row.length === 1 && row[0] === '';

/**
 * Removes blank lines. In a single-column file a blank line is an empty value,
 * so there only leading and trailing blank lines are removed.
 */
export function dropBlankLines(rows: string[][]): string[][] {
  let start = 0;
  let end = rows.length;
  while (start < end && isBlankLine(rows[start])) start++;
  while (end > start && isBlankLine(rows[end - 1])) end--;
  const counts = new Map<number, number>();
  for (let r = start; r < Math.min(end, start + 1000); r++) {
    if (!isBlankLine(rows[r])) counts.set(rows[r].length, (counts.get(rows[r].length) ?? 0) + 1);
  }
  let modal = 1;
  let most = 0;
  for (const [w, n] of counts) {
    if (n > most) {
      most = n;
      modal = w;
    }
  }
  const trimmed = rows.slice(start, end);
  return modal <= 1 ? trimmed : trimmed.filter(row => !isBlankLine(row));
}

export function parseText(input: string, options: ParseOptions = {}): ParseResult {
  const text = stripBom(input);
  const delimiter = !options.delimiter || options.delimiter === 'auto' ? detectDelimiter(text) : options.delimiter;
  const warnings: string[] = [];

  const result = Papa.parse<string[]>(text, { delimiter, skipEmptyLines: false, quoteChar: '"', escapeChar: '"' });
  const rows = dropBlankLines(result.data);

  for (const error of result.errors) {
    if (warnings.length >= MAX_WARNINGS) break;
    const where = error.row !== undefined ? `Row ${error.row + 1}: ` : '';
    warnings.push(`${where}${error.message}`);
  }

  const hasHeader = options.header === 'yes' ? true : options.header === 'no' ? false : detectHeader(rows);
  const headerRow = hasHeader && rows.length > 0 ? rows[0] : [];
  const dataRows = hasHeader ? rows.slice(1) : rows;

  // Expected width: the most common field count (or the header's width).
  const widthCounts = new Map<number, number>();
  for (const row of dataRows) widthCounts.set(row.length, (widthCounts.get(row.length) ?? 0) + 1);
  let expected = headerRow.length;
  if (!hasHeader) {
    let most = 0;
    for (const [w, n] of widthCounts) if (n > most) { most = n; expected = w; }
  }

  let malformedRows = 0;
  let width = expected;
  for (let r = 0; r < dataRows.length; r++) {
    const len = dataRows[r].length;
    if (len !== expected) {
      malformedRows++;
      if (len > width) width = len;
      if (warnings.length < MAX_WARNINGS) {
        warnings.push(`Row ${r + 1 + (hasHeader ? 1 : 0)}: expected ${expected} fields but found ${len}.`);
      }
    }
  }
  if (malformedRows > 0 && warnings.length >= MAX_WARNINGS) {
    warnings.push(`${malformedRows.toLocaleString('en-US')} rows in total have an unexpected number of fields.`);
  }

  const names = uniqueNames(Array.from({ length: width }, (_, i) => headerRow[i] ?? ''));
  const rowCount = dataRows.length;
  const columns: Column[] = [];
  for (let c = 0; c < width; c++) {
    const raw = new Array<string>(rowCount);
    for (let r = 0; r < rowCount; r++) raw[r] = dataRows[r][c] ?? '';
    columns.push(buildColumn(`c${c}`, names[c], raw));
  }

  return {
    dataset: { name: options.name ?? 'Pasted data', columns, rowCount },
    delimiter,
    hasHeader,
    warnings,
    malformedRows,
  };
}

