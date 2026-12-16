import type { Dataset } from '../core/types';
import { mayModify, type QueryResult, type SqlTablePayload } from './engine';
import type { SqlRequest, SqlResponse } from './sql.worker';

/**
 * Main-thread client for the SQL worker. The worker (and the ~1 MB SQLite
 * WebAssembly binary) is only created when the SQL Workspace is first used.
 * Cancelling a query terminates the worker; the next query starts a fresh one.
 */

export class SqlCancelledError extends Error {
  constructor() {
    super('Query cancelled.');
  }
}

let worker: Worker | null = null;
let loadedDataset: Dataset | null = null;
let loadPromise: Promise<void> | null = null;
let nextId = 0;
let engineVersion = '';
type SqlReply = Exclude<SqlResponse, { type: 'progress' }>;
type DistributiveOmit<T, K extends PropertyKey> = T extends unknown ? Omit<T, K> : never;

const pending = new Map<number, { resolve: (r: SqlReply) => void; reject: (e: Error) => void; onProgress?: (done: number) => void }>();

function ensureWorker(): Worker {
  if (worker) return worker;
  worker = new Worker(new URL('./sql.worker.ts', import.meta.url), { type: 'module' });
  worker.onmessage = (event: MessageEvent<SqlResponse>) => {
    const msg = event.data;
    const entry = pending.get(msg.id);
    if (!entry) return;
    if ('type' in msg && msg.type === 'progress') {
      entry.onProgress?.(msg.done);
      return;
    }
    const reply = msg as SqlReply;
    pending.delete(msg.id);
    entry.resolve(reply);
  };
  worker.onerror = event => {
    event.preventDefault();
    const error = new Error(`The SQL engine failed to start: ${event.message || 'unknown error'}`);
    for (const entry of pending.values()) entry.reject(error);
    pending.clear();
    reset();
  };
  return worker;
}

function reset() {
  worker?.terminate();
  worker = null;
  loadedDataset = null;
  loadPromise = null;
}

function send(request: DistributiveOmit<SqlRequest, 'id'>, onProgress?: (done: number) => void): Promise<SqlReply> {
  const w = ensureWorker();
  const id = ++nextId;
  return new Promise((resolve, reject) => {
    pending.set(id, { resolve, reject, onProgress });
    w.postMessage({ ...request, id } as SqlRequest);
  });
}

export function toPayload(dataset: Dataset): SqlTablePayload {
  return {
    rowCount: dataset.rowCount,
    columns: dataset.columns.map(c => ({ name: c.name, type: c.type, raw: c.raw, nulls: c.nulls, num: c.num })),
  };
}

/** Loads `dataset` into the worker unless it is already loaded. */
export function ensureLoaded(dataset: Dataset, onProgress?: (done: number) => void): Promise<void> {
  if (loadedDataset === dataset && loadPromise) return loadPromise;
  loadedDataset = dataset;
  loadPromise = send({ type: 'load', payload: toPayload(dataset) }, onProgress).then(r => {
    if (!r.ok) throw new Error(r.error);
    if (r.type !== 'loaded') throw new Error('Could not load the data into the SQL engine.');
    engineVersion = r.version;
  });
  loadPromise.catch(() => {
    if (loadedDataset === dataset) reset();
  });
  return loadPromise;
}

export function getEngineVersion() {
  return engineVersion;
}

export async function query(dataset: Dataset, sql: string, onProgress?: (done: number) => void): Promise<QueryResult> {
  await ensureLoaded(dataset, onProgress);
  const r = await send({ type: 'query', sql, columnNames: dataset.columns.map(c => c.name) });
  // Changes made with SQL are not kept: reload the table before the next query.
  if (mayModify(sql) && loadedDataset === dataset) {
    loadedDataset = null;
    loadPromise = null;
  }
  if (!r.ok) throw new Error(r.error);
  if (r.type !== 'result') throw new Error('Unexpected response from the SQL engine.');
  return r.result;
}

/** Stops whatever the worker is doing. */
export function cancel() {
  const error = new SqlCancelledError();
  for (const entry of pending.values()) entry.reject(error);
  pending.clear();
  reset();
}
