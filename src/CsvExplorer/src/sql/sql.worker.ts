import sqlite3InitModule from '@sqlite.org/sqlite-wasm';
import { explainSqlError, loadTable, runQuery, type Oo1Db, type SqlTablePayload } from './engine';

/**
 * SQL worker: owns an in-memory SQLite database. The data never leaves the
 * browser and is never written to storage (no OPFS, no persistence).
 */

export type SqlRequest =
  | { id: number; type: 'load'; payload: SqlTablePayload }
  | { id: number; type: 'query'; sql: string; columnNames: string[] };

export type SqlResponse =
  | { id: number; ok: true; type: 'loaded'; ms: number; version: string }
  | { id: number; ok: true; type: 'result'; result: import('./engine').QueryResult }
  | { id: number; ok: false; error: string }
  | { id: number; type: 'progress'; done: number };

const ctx = self as unknown as { postMessage(message: SqlResponse): void; onmessage: ((event: MessageEvent<SqlRequest>) => void) | null };
let dbPromise: Promise<{ db: Oo1Db; version: string }> | null = null;

function getDb() {
  dbPromise ??= sqlite3InitModule().then(sqlite3 => ({
    db: new sqlite3.oo1.DB(':memory:', 'c') as unknown as Oo1Db,
    version: sqlite3.version.libVersion,
  }));
  return dbPromise;
}

ctx.onmessage = async (event: MessageEvent<SqlRequest>) => {
  const msg = event.data;
  try {
    const { db, version } = await getDb();
    if (msg.type === 'load') {
      const t0 = performance.now();
      loadTable(db, msg.payload, done => ctx.postMessage({ id: msg.id, type: 'progress', done } satisfies SqlResponse));
      ctx.postMessage({ id: msg.id, ok: true, type: 'loaded', ms: performance.now() - t0, version } satisfies SqlResponse);
    } else {
      const result = runQuery(db, msg.sql);
      ctx.postMessage({ id: msg.id, ok: true, type: 'result', result } satisfies SqlResponse);
    }
  } catch (e) {
    const message = e instanceof Error ? e.message : String(e);
    const columnNames = msg.type === 'query' ? msg.columnNames : [];
    ctx.postMessage({ id: msg.id, ok: false, error: explainSqlError(message, columnNames) } satisfies SqlResponse);
  }
};
