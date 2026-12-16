/**
 * SQL engine: loads a dataset into an in-memory SQLite database (table `dataset`)
 * and runs queries. Works with any initialised sqlite3 module (browser worker or
 * Node in tests). Nothing is written to disk: the database lives in memory only.
 */

import type { DataType } from '../core/types';

/** Column data sent to the SQL worker. `num` uses NaN for null or unparsed values. */
export interface SqlColumn {
  name: string;
  type: DataType;
  raw: readonly string[];
  nulls: Uint8Array;
  num: Float64Array | null;
}

export interface SqlTablePayload {
  rowCount: number;
  columns: SqlColumn[];
}

export interface QueryResult {
  columns: string[];
  /** Row-major values as returned by SQLite (number, string, null; blobs become text). */
  rows: (string | number | null)[][];
  rowCount: number;
  truncated: boolean;
  ms: number;
  /** Number of statements executed. */
  statements: number;
  /** Rows changed by the last data-changing statement, if any. */
  changes: number;
}

export const TABLE_NAME = 'dataset';
export const MAX_RESULT_ROWS = 200_000;

export const SQL_TYPES: Record<DataType, string> = {
  number: 'REAL',
  boolean: 'INTEGER',
  date: 'TEXT',
  text: 'TEXT',
};

/** Quotes an identifier for SQLite ("a ""b"""). */
export function quoteIdent(name: string): string {
  return `"${name.replace(/"/g, '""')}"`;
}

function pad(n: number, width = 2) {
  return String(n).padStart(width, '0');
}

/** Dates are stored as ISO text so SQLite's date functions work on them. */
export function sqlDate(ms: number): string {
  const d = new Date(ms);
  const date = `${pad(d.getUTCFullYear(), 4)}-${pad(d.getUTCMonth() + 1)}-${pad(d.getUTCDate())}`;
  if (d.getUTCHours() === 0 && d.getUTCMinutes() === 0 && d.getUTCSeconds() === 0) return date;
  return `${date} ${pad(d.getUTCHours())}:${pad(d.getUTCMinutes())}:${pad(d.getUTCSeconds())}`;
}

export function sqlValue(column: SqlColumn, row: number): string | number | null {
  if (column.nulls[row]) return null;
  const v = column.num ? column.num[row] : NaN;
  if (Number.isNaN(v)) return column.raw[row];
  switch (column.type) {
    case 'number':
    case 'boolean':
      return v;
    case 'date':
      return sqlDate(v);
    default:
      return column.raw[row];
  }
}

/** Minimal subset of the sqlite3 OO1 API used here. */
export interface Oo1Db {
  exec(options: Record<string, unknown> | string): unknown;
  prepare(sql: string): Oo1Stmt;
  changes(): number;
  close(): void;
}

interface Oo1Stmt {
  bind(values: unknown[]): Oo1Stmt;
  step(): boolean;
  reset(clearBindings?: boolean): Oo1Stmt;
  finalize(): void;
  getColumnNames(): string[];
  get(target: unknown[]): unknown[];
  columnCount: number;
}

/** Creates (or replaces) the `dataset` table and inserts every row in one transaction. */
export function loadTable(db: Oo1Db, payload: SqlTablePayload, onProgress?: (done: number) => void): void {
  db.exec(`DROP TABLE IF EXISTS ${TABLE_NAME}`);
  if (payload.columns.length === 0) {
    db.exec(`CREATE TABLE ${TABLE_NAME} (_empty TEXT)`);
    return;
  }
  const defs = payload.columns.map(c => `${quoteIdent(c.name)} ${SQL_TYPES[c.type]}`).join(', ');
  db.exec(`CREATE TABLE ${TABLE_NAME} (${defs})`);
  // Rows are sent to SQLite in batches as one JSON text value and expanded by
  // json_each() inside SQLite. One call into WebAssembly per batch is far faster
  // than binding millions of individual values. Values stay parameters (never
  // spliced into SQL text), so the data cannot change the statement.
  const width = payload.columns.length;
  const select = payload.columns.map((_, c) => `value ->> ${c}`).join(', ');
  const insert = db.prepare(`INSERT INTO ${TABLE_NAME} SELECT ${select} FROM json_each(?)`);
  const BATCH = 5_000;
  db.exec('BEGIN');
  try {
    for (let start = 0; start < payload.rowCount; start += BATCH) {
      const end = Math.min(payload.rowCount, start + BATCH);
      const rows = new Array<(string | number | null)[]>(end - start);
      for (let r = start; r < end; r++) {
        const row = new Array<string | number | null>(width);
        for (let c = 0; c < width; c++) row[c] = sqlValue(payload.columns[c], r);
        rows[r - start] = row;
      }
      insert.bind([JSON.stringify(rows)]).step();
      insert.reset(true);
      if (onProgress && start % 20_000 === 0) onProgress(start);
    }
    db.exec('COMMIT');
  } catch (e) {
    db.exec('ROLLBACK');
    throw e;
  } finally {
    insert.finalize();
  }
}

/** Splits SQL into statements, respecting quotes and comments. */
export function splitStatements(sql: string): string[] {
  const out: string[] = [];
  let start = 0;
  let i = 0;
  while (i < sql.length) {
    const ch = sql[i];
    if (ch === "'" || ch === '"' || ch === '`' || ch === '[') {
      const close = ch === '[' ? ']' : ch;
      i++;
      while (i < sql.length) {
        if (sql[i] === close) {
          if (close !== ']' && sql[i + 1] === close) {
            i += 2;
            continue;
          }
          break;
        }
        i++;
      }
      i++;
    } else if (ch === '-' && sql[i + 1] === '-') {
      while (i < sql.length && sql[i] !== '\n') i++;
    } else if (ch === '/' && sql[i + 1] === '*') {
      const end = sql.indexOf('*/', i + 2);
      i = end < 0 ? sql.length : end + 2;
    } else if (ch === ';') {
      out.push(sql.slice(start, i));
      start = ++i;
    } else i++;
  }
  out.push(sql.slice(start));
  return out.filter(s => stripComments(s).trim() !== '');
}

function stripComments(sql: string): string {
  return sql.replace(/--[^\n]*/g, '').replace(/\/\*[\s\S]*?\*\//g, '');
}

function normaliseValue(v: unknown): string | number | null {
  if (v === null || v === undefined) return null;
  if (typeof v === 'number' || typeof v === 'string') return v;
  if (typeof v === 'bigint') return Number.isSafeInteger(Number(v)) ? Number(v) : v.toString();
  if (v instanceof Uint8Array) return `[blob ${v.length} bytes]`;
  return String(v);
}

/**
 * Runs one or more statements. The result of the last statement that returns
 * columns is reported (like most SQL consoles).
 */
export function runQuery(db: Oo1Db, sql: string, maxRows = MAX_RESULT_ROWS): QueryResult {
  const started = performance.now();
  const statements = splitStatements(sql);
  if (statements.length === 0) throw new Error('Enter a SQL query to run.');
  let result: Omit<QueryResult, 'ms' | 'statements' | 'changes'> = { columns: [], rows: [], rowCount: 0, truncated: false };
  let changes = 0;
  for (const text of statements) {
    const stmt = db.prepare(text);
    try {
      if (stmt.columnCount === 0) {
        while (stmt.step()) {
          /* run to completion */
        }
        changes = db.changes();
        continue;
      }
      const columns = stmt.getColumnNames();
      const rows: (string | number | null)[][] = [];
      let rowCount = 0;
      while (stmt.step()) {
        rowCount++;
        if (rows.length < maxRows) rows.push(stmt.get([]).map(normaliseValue));
      }
      result = { columns, rows, rowCount, truncated: rowCount > rows.length };
    } finally {
      stmt.finalize();
    }
  }
  return { ...result, ms: performance.now() - started, statements: statements.length, changes };
}

/**
 * True when the SQL may change the database (INSERT, UPDATE, DELETE, DROP, …).
 * The client then reloads the table before the next query, so the `dataset`
 * table always matches the data shown in the app. False positives (e.g. a column
 * named "update") only cause an unnecessary reload.
 */
export function mayModify(sql: string): boolean {
  const code = splitStatements(sql)
    .map(s => stripComments(s).replace(/'(?:[^']|'')*'/g, "''"))
    .join(';');
  return /\b(insert|update|delete|drop|alter|create|replace|attach|detach|vacuum|reindex|pragma)\b/i.test(code);
}

/** Rewrites SQLite's messages into something actionable. */
export function explainSqlError(message: string, columnNames: readonly string[]): string {
  const clean = message.replace(/^SQLITE_[A-Z_]+:\s*(sqlite3 result code \d+:\s*)?/i, '').trim();
  const noColumn = /no such column:\s*(.+)$/i.exec(clean);
  if (noColumn) {
    const wanted = noColumn[1].trim();
    const lower = wanted.toLowerCase().replace(/^.*\./, '');
    const close = columnNames.filter(n => n.toLowerCase() === lower || n.toLowerCase().includes(lower) || lower.includes(n.toLowerCase()));
    let hint = `Column ${wanted} does not exist.`;
    if (close.length) hint += ` Did you mean ${close.slice(0, 3).map(quoteIdent).join(', ')}?`;
    if (columnNames.some(n => /[^A-Za-z0-9_]/.test(n))) hint += ' Column names with spaces or symbols must be in double quotes, e.g. "Unit Price".';
    else hint += ` If you meant the text value, use single quotes: '${wanted.replace(/'/g, "''")}'.`;
    return hint;
  }
  const noTable = /no such table:\s*(.+)$/i.exec(clean);
  if (noTable) return `Table ${noTable[1]} does not exist. Your data is in the table named "${TABLE_NAME}".`;
  if (/syntax error/i.test(clean)) return `${clean[0].toUpperCase()}${clean.slice(1)}. Check commas, brackets and quotes near that point.`;
  if (/incomplete input/i.test(clean)) return 'The query is incomplete. Check for a missing closing bracket or quote.';
  return clean ? clean[0].toUpperCase() + clean.slice(1) : 'The query failed.';
}

export const EXAMPLE_QUERIES: { title: string; sql: (cols: readonly { name: string; type: DataType }[]) => string }[] = [
  { title: 'First 100 rows', sql: () => `SELECT *\nFROM ${TABLE_NAME}\nLIMIT 100;` },
  {
    title: 'Count rows by a column',
    sql: cols => {
      const c = cols.find(c => c.type === 'text') ?? cols[0];
      const q = c ? quoteIdent(c.name) : '1';
      return `SELECT ${q}, COUNT(*) AS rows\nFROM ${TABLE_NAME}\nGROUP BY ${q}\nORDER BY rows DESC;`;
    },
  },
  {
    title: 'Summary of a number column',
    sql: cols => {
      const c = cols.find(c => c.type === 'number');
      if (!c) return `SELECT COUNT(*) AS rows FROM ${TABLE_NAME};`;
      const q = quoteIdent(c.name);
      return `SELECT\n  COUNT(${q}) AS values_count,\n  SUM(${q}) AS total,\n  AVG(${q}) AS average,\n  MIN(${q}) AS minimum,\n  MAX(${q}) AS maximum\nFROM ${TABLE_NAME};`;
    },
  },
  {
    title: 'Group by month',
    sql: cols => {
      const d = cols.find(c => c.type === 'date');
      const n = cols.find(c => c.type === 'number');
      if (!d) return `SELECT * FROM ${TABLE_NAME} LIMIT 100;`;
      const value = n ? `, SUM(${quoteIdent(n.name)}) AS total` : '';
      return `SELECT strftime('%Y-%m', ${quoteIdent(d.name)}) AS month, COUNT(*) AS rows${value}\nFROM ${TABLE_NAME}\nGROUP BY month\nORDER BY month;`;
    },
  },
  {
    title: 'Find duplicate values',
    sql: cols => {
      const c = cols[0];
      if (!c) return `SELECT * FROM ${TABLE_NAME};`;
      const q = quoteIdent(c.name);
      return `SELECT ${q}, COUNT(*) AS copies\nFROM ${TABLE_NAME}\nGROUP BY ${q}\nHAVING COUNT(*) > 1\nORDER BY copies DESC;`;
    },
  },
  {
    title: 'Rows with missing values',
    sql: cols => {
      const where = cols.slice(0, 6).map(c => `${quoteIdent(c.name)} IS NULL`).join('\n   OR ');
      return `SELECT *\nFROM ${TABLE_NAME}\nWHERE ${where || '0'}\nLIMIT 100;`;
    },
  },
];
