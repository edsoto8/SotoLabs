/**
 * Engine benchmarks: times each engine on the generated sales dataset at
 * 100 → 500,000 rows. Run with `npm run bench` (builds this file for Node and
 * runs it). Prints a Markdown table; pass --json for machine-readable output.
 *
 * These measure the pure engines in Node (V8), which is what runs in the
 * browser's workers and main thread; UI rendering is measured separately by
 * scripts/browser-benchmark.cjs.
 */
import sqlite3InitModule from '@sqlite.org/sqlite-wasm';
import { groupBy } from '../src/core/aggregate';
import { allRows } from '../src/core/dataset';
import { exportDataset } from '../src/core/export';
import { applyFilters } from '../src/core/filter';
import { parseText } from '../src/core/parser';
import { pivot } from '../src/core/pivot';
import { sortRows } from '../src/core/sort';
import { profileColumn } from '../src/core/stats';
import { applyStep } from '../src/core/transform';
import type { Dataset } from '../src/core/types';
import { createSalesCsv } from '../src/samples/samples';
import { loadTable, runQuery, type Oo1Db } from '../src/sql/engine';
import { toPayload } from '../src/sql/sqlClient';

const SIZES = [100, 1_000, 10_000, 100_000, 500_000];
const json = process.argv.includes('--json');

function time<T>(fn: () => T): { ms: number; value: T } {
  const t0 = performance.now();
  const value = fn();
  return { ms: performance.now() - t0, value };
}

const id = (ds: Dataset, name: string) => ds.columns.find(c => c.name === name)!.id;

async function main() {
  const sqlite3 = await sqlite3InitModule();
  const results: Record<string, number | string>[] = [];

  for (const n of SIZES) {
    const text = createSalesCsv(n, 42);
    const row: Record<string, number | string> = { rows: n, sizeMB: +(text.length / 1e6).toFixed(1) };

    global.gc?.();
    const heapBefore = process.memoryUsage().heapUsed;
    const parsed = time(() => parseText(text, { name: 'bench' }));
    const ds = parsed.value.dataset;
    row.parse = parsed.ms;
    global.gc?.();
    row.heapMB = +((process.memoryUsage().heapUsed - heapBefore) / 1e6).toFixed(0);

    const all = allRows(ds.rowCount);
    row.filter = time(() =>
      applyFilters(
        ds,
        {
          logic: 'and',
          conditions: [
            { id: 'a', columnId: id(ds, 'Region'), operator: 'equals', value: 'north' },
            { id: 'b', columnId: id(ds, 'Amount'), operator: 'gt', value: '100' },
          ],
        },
        { search: 'office', searchColumnIds: ds.columns.map(c => c.id) },
      ),
    ).ms;
    row.sort = time(() =>
      sortRows(ds, all, [
        { columnId: id(ds, 'Customer'), direction: 'asc' },
        { columnId: id(ds, 'Amount'), direction: 'desc' },
      ]),
    ).ms;
    row.profileAll = time(() => ds.columns.forEach(c => profileColumn(c))).ms;
    row.groupBy = time(() =>
      groupBy(ds, all, [id(ds, 'Region'), id(ds, 'Department')], [
        { columnId: null, fn: 'count' },
        { columnId: id(ds, 'Amount'), fn: 'sum' },
        { columnId: id(ds, 'Amount'), fn: 'avg' },
        { columnId: id(ds, 'Customer'), fn: 'countDistinct' },
      ]),
    ).ms;
    row.pivot = time(() => pivot(ds, all, { rowIds: [id(ds, 'Region')], columnIds: [id(ds, 'Department')], valueId: id(ds, 'Amount'), fn: 'sum' })).ms;
    row.calcColumn = time(() => applyStep(ds, { kind: 'calculatedColumn', name: 'Net', expression: 'ROUND([UnitPrice] * Quantity * (1 - Discount), 2)' })).ms;
    row.exportCsv = time(() => exportDataset(ds, 'csv', { safe: true })).ms;

    const db = new sqlite3.oo1.DB(':memory:', 'c') as unknown as Oo1Db;
    row.sqlLoad = time(() => loadTable(db, toPayload(ds))).ms;
    row.sqlQuery = time(() => runQuery(db, 'SELECT Region, COUNT(*), SUM(Amount) FROM dataset GROUP BY Region ORDER BY 3 DESC')).ms;
    db.close();

    results.push(row);
    if (!json) process.stderr.write(`  ${n.toLocaleString('en-US')} rows done\n`);
  }

  if (json) {
    console.log(JSON.stringify(results, null, 2));
    return;
  }
  const cols = ['rows', 'sizeMB', 'parse', 'heapMB', 'filter', 'sort', 'profileAll', 'groupBy', 'pivot', 'calcColumn', 'exportCsv', 'sqlLoad', 'sqlQuery'];
  const fmt = (k: string, v: number | string) =>
    typeof v === 'number' && !['rows', 'sizeMB', 'heapMB'].includes(k) ? (v < 10 ? v.toFixed(1) : Math.round(v).toLocaleString('en-US')) : v.toLocaleString('en-US');
  console.log(`| ${cols.join(' | ')} |`);
  console.log(`| ${cols.map(() => '---:').join(' | ')} |`);
  for (const r of results) console.log(`| ${cols.map(k => fmt(k, r[k])).join(' | ')} |`);
  console.log(`\nNode ${process.version}, ${process.platform}/${process.arch}. Times in milliseconds; heapMB is the JS heap growth after parsing.`);
}

void main();
