import { jsonValue } from './dataset';
import { parseNumber } from './inference';
import type { Column, Dataset } from './types';

/** Export engine: CSV, TSV, JSON and XLSX, with optional formula-injection protection. */

export type ExportFormat = 'csv' | 'tsv' | 'json' | 'xlsx';

export const EXPORT_FORMATS: { format: ExportFormat; label: string; extension: string; mime: string }[] = [
  { format: 'csv', label: 'CSV', extension: 'csv', mime: 'text/csv;charset=utf-8' },
  { format: 'tsv', label: 'TSV', extension: 'tsv', mime: 'text/tab-separated-values;charset=utf-8' },
  { format: 'json', label: 'JSON', extension: 'json', mime: 'application/json;charset=utf-8' },
  {
    format: 'xlsx',
    label: 'Excel (.xlsx)',
    extension: 'xlsx',
    mime: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
  },
];

export interface ExportOptions {
  /** Rows to export, in order (default: all rows). */
  rows?: ArrayLike<number>;
  /** Columns to export, in order (default: all columns). */
  columnIds?: readonly string[];
  /**
   * Spreadsheet-safe mode: prefixes values that a spreadsheet would run as a
   * formula (=, +, -, @, tab, CR) with an apostrophe. Plain numbers like -5 are left alone.
   */
  safe?: boolean;
  includeHeader?: boolean;
}

const FORMULA_START = /^[=+\-@\t\r]/;

/** Neutralises values that spreadsheet apps would interpret as formulas (OWASP CSV injection). */
export function sanitizeForSpreadsheet(value: string): string {
  if (!FORMULA_START.test(value)) return value;
  if (!Number.isNaN(parseNumber(value))) return value;
  return `'${value}`;
}

function quoteField(value: string, delimiter: string): string {
  const needsQuotes =
    value.includes(delimiter) || value.includes('"') || value.includes('\n') || value.includes('\r') ||
    value !== value.trim();
  return needsQuotes ? `"${value.replace(/"/g, '""')}"` : value;
}

function selectColumns(dataset: Dataset, columnIds?: readonly string[]): Column[] {
  if (!columnIds) return [...dataset.columns];
  return columnIds.map(id => dataset.columns.find(c => c.id === id)).filter((c): c is Column => c !== undefined);
}

function rowCount(dataset: Dataset, rows?: ArrayLike<number>) {
  return rows ? rows.length : dataset.rowCount;
}

/** CSV / TSV text (RFC 4180 quoting, CRLF line endings). */
export function toDelimited(dataset: Dataset, delimiter: string, options: ExportOptions = {}): string {
  const columns = selectColumns(dataset, options.columnIds);
  const safe = options.safe ?? false;
  const cell = (v: string) => quoteField(safe ? sanitizeForSpreadsheet(v) : v, delimiter);
  const lines: string[] = [];
  if (options.includeHeader !== false) lines.push(columns.map(c => cell(c.name)).join(delimiter));
  const n = rowCount(dataset, options.rows);
  for (let i = 0; i < n; i++) {
    const r = options.rows ? options.rows[i] : i;
    let line = '';
    for (let c = 0; c < columns.length; c++) {
      if (c > 0) line += delimiter;
      line += cell(columns[c].raw[r]);
    }
    lines.push(line);
  }
  return lines.join('\r\n') + (lines.length ? '\r\n' : '');
}

/** JSON array of row objects with typed values (numbers, booleans, null). */
export function toJson(dataset: Dataset, options: ExportOptions = {}): string {
  const columns = selectColumns(dataset, options.columnIds);
  const n = rowCount(dataset, options.rows);
  const out: Record<string, unknown>[] = new Array(n);
  for (let i = 0; i < n; i++) {
    const r = options.rows ? options.rows[i] : i;
    const obj: Record<string, unknown> = Object.create(null);
    for (const column of columns) obj[column.name] = jsonValue(column, r);
    out[i] = obj;
  }
  return JSON.stringify(out, null, n <= 10_000 ? 2 : undefined);
}

// ---------------------------------------------------------------------------
// XLSX (Office Open XML) — a minimal workbook packed in an uncompressed ZIP.
// ---------------------------------------------------------------------------

function xmlEscape(value: string): string {
  return value
    // Characters that are not allowed in XML 1.0 at all.
    .replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F￾￿]/g, '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function columnLetter(index: number): string {
  let s = '';
  let n = index + 1;
  while (n > 0) {
    const m = (n - 1) % 26;
    s = String.fromCharCode(65 + m) + s;
    n = Math.floor((n - 1) / 26);
  }
  return s;
}

const CRC_TABLE = (() => {
  const table = new Uint32Array(256);
  for (let n = 0; n < 256; n++) {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    table[n] = c >>> 0;
  }
  return table;
})();

export function crc32(data: Uint8Array): number {
  let crc = 0xffffffff;
  for (let i = 0; i < data.length; i++) crc = CRC_TABLE[(crc ^ data[i]) & 0xff] ^ (crc >>> 8);
  return (crc ^ 0xffffffff) >>> 0;
}

/** Builds a ZIP archive with stored (uncompressed) entries. */
export function zipStore(files: { name: string; data: Uint8Array }[]): Uint8Array {
  const encoder = new TextEncoder();
  const parts: Uint8Array[] = [];
  const central: Uint8Array[] = [];
  let offset = 0;

  for (const file of files) {
    const name = encoder.encode(file.name);
    const crc = crc32(file.data);
    const size = file.data.length;

    const local = new DataView(new ArrayBuffer(30));
    local.setUint32(0, 0x04034b50, true);
    local.setUint16(4, 20, true); // version needed
    local.setUint16(6, 0x0800, true); // UTF-8 names
    local.setUint16(8, 0, true); // stored
    local.setUint32(14, crc, true);
    local.setUint32(18, size, true);
    local.setUint32(22, size, true);
    local.setUint16(26, name.length, true);
    parts.push(new Uint8Array(local.buffer), name, file.data);

    const entry = new DataView(new ArrayBuffer(46));
    entry.setUint32(0, 0x02014b50, true);
    entry.setUint16(4, 20, true);
    entry.setUint16(6, 20, true);
    entry.setUint16(8, 0x0800, true);
    entry.setUint16(10, 0, true);
    entry.setUint32(16, crc, true);
    entry.setUint32(20, size, true);
    entry.setUint32(24, size, true);
    entry.setUint16(28, name.length, true);
    entry.setUint32(42, offset, true);
    central.push(new Uint8Array(entry.buffer), name);

    offset += 30 + name.length + size;
  }

  const centralSize = central.reduce((n, p) => n + p.length, 0);
  const end = new DataView(new ArrayBuffer(22));
  end.setUint32(0, 0x06054b50, true);
  end.setUint16(8, files.length, true);
  end.setUint16(10, files.length, true);
  end.setUint32(12, centralSize, true);
  end.setUint32(16, offset, true);

  const all = [...parts, ...central, new Uint8Array(end.buffer)];
  const total = all.reduce((n, p) => n + p.length, 0);
  const out = new Uint8Array(total);
  let pos = 0;
  for (const p of all) {
    out.set(p, pos);
    pos += p.length;
  }
  return out;
}

export function toXlsx(dataset: Dataset, options: ExportOptions = {}, sheetName = 'Data'): Uint8Array {
  const columns = selectColumns(dataset, options.columnIds);
  const n = rowCount(dataset, options.rows);
  const rows: string[] = [];
  let rowNumber = 1;

  if (options.includeHeader !== false) {
    const cells = columns.map(
      (c, i) => `<c r="${columnLetter(i)}1" t="inlineStr" s="1"><is><t xml:space="preserve">${xmlEscape(c.name)}</t></is></c>`,
    );
    rows.push(`<row r="1">${cells.join('')}</row>`);
    rowNumber = 2;
  }

  for (let i = 0; i < n; i++, rowNumber++) {
    const r = options.rows ? options.rows[i] : i;
    let cells = '';
    for (let c = 0; c < columns.length; c++) {
      const column = columns[c];
      if (column.nulls[r] && column.raw[r].trim() === '') continue;
      const ref = `${columnLetter(c)}${rowNumber}`;
      const v = column.num?.[r];
      if (column.type === 'number' && v !== undefined && Number.isFinite(v)) {
        cells += `<c r="${ref}"><v>${v}</v></c>`;
      } else if (column.type === 'boolean' && v !== undefined && !Number.isNaN(v)) {
        cells += `<c r="${ref}" t="b"><v>${v}</v></c>`;
      } else {
        cells += `<c r="${ref}" t="inlineStr"><is><t xml:space="preserve">${xmlEscape(column.raw[r])}</t></is></c>`;
      }
    }
    rows.push(`<row r="${rowNumber}">${cells}</row>`);
  }

  const safeName = sheetName.replace(/[[\]:*?/\\]/g, ' ').slice(0, 31) || 'Data';
  const enc = new TextEncoder();
  const xml = (s: string) => enc.encode(`<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n${s}`);

  return zipStore([
    {
      name: '[Content_Types].xml',
      data: xml(
        '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">' +
          '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>' +
          '<Default Extension="xml" ContentType="application/xml"/>' +
          '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>' +
          '<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>' +
          '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>' +
          '</Types>',
      ),
    },
    {
      name: '_rels/.rels',
      data: xml(
        '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' +
          '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>' +
          '</Relationships>',
      ),
    },
    {
      name: 'xl/workbook.xml',
      data: xml(
        '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">' +
          `<sheets><sheet name="${xmlEscape(safeName)}" sheetId="1" r:id="rId1"/></sheets></workbook>`,
      ),
    },
    {
      name: 'xl/_rels/workbook.xml.rels',
      data: xml(
        '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' +
          '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>' +
          '<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>' +
          '</Relationships>',
      ),
    },
    {
      name: 'xl/styles.xml',
      data: xml(
        '<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">' +
          '<fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>' +
          '<fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>' +
          '<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>' +
          '<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>' +
          '<cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>' +
          '<xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/></cellXfs>' +
          '</styleSheet>',
      ),
    },
    {
      name: 'xl/worksheets/sheet1.xml',
      data: xml(
        '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">' +
          (options.includeHeader !== false ? '<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>' : '') +
          `<sheetData>${rows.join('')}</sheetData></worksheet>`,
      ),
    },
  ]);
}

/** Serialises a dataset in a text format, or returns XLSX bytes. */
export function exportDataset(dataset: Dataset, format: ExportFormat, options: ExportOptions = {}): string | Uint8Array {
  switch (format) {
    case 'csv':
      return toDelimited(dataset, ',', options);
    case 'tsv':
      return toDelimited(dataset, '\t', options);
    case 'json':
      return toJson(dataset, options);
    case 'xlsx':
      return toXlsx(dataset, options, dataset.name);
  }
}

/** A filename-safe version of a dataset name. */
export function safeFileName(name: string): string {
  return name.replace(/\.[a-z0-9]{2,5}$/i, '').replace(/[^\w\- ]+/g, '').trim().replace(/\s+/g, '-') || 'data';
}
