import sqlite3InitModule from '@sqlite.org/sqlite-wasm';
import { beforeAll, describe, expect, it } from 'vitest';
import { buildChartData, ChartConfigError, DEFAULT_CHART, MAX_SLICES, suggestCharts, type ChartConfig } from '../../src/core/chartData';
import { allRows } from '../../src/core/dataset';
import { parseText } from '../../src/core/parser';
import { createSalesCsv } from '../../src/samples/samples';
import { explainSqlError, loadTable, quoteIdent, runQuery, splitStatements, sqlDate, type Oo1Db } from '../../src/sql/engine';
import { toPayload } from '../../src/sql/sqlClient';
import { columnId, csv, people } from './helpers';

const cfg = (patch: Partial<ChartConfig>): ChartConfig => ({ ...DEFAULT_CHART, ...patch });

describe('chart data', () => {
  it('aggregates categories and sorts by value', () => {
    const ds = people();
    const data = buildChartData(ds, allRows(ds.rowCount), cfg({ xId: columnId(ds, 'dept'), yId: null, fn: 'count' }));
    expect(data.kind).toBe('category');
    if (data.kind !== 'category') return;
    // "Sales" and "sales" are different labels in the raw data.
    expect(data.labels[0]).toBe('Engineering');
    expect(data.values.reduce((a, b) => a + b, 0)).toBe(6);
    expect(data.valueLabel).toBe('Count of rows');
  });

  it('sums a numeric value per category', () => {
    const ds = people();
    const data = buildChartData(ds, allRows(ds.rowCount), cfg({ xId: columnId(ds, 'dept'), yId: columnId(ds, 'salary'), fn: 'sum', sort: 'label' }));
    if (data.kind !== 'category') throw new Error('expected category');
    // Labels that differ only in case compare equal, so they keep their first-seen order.
    expect(data.labels).toEqual(['Engineering', 'Marketing', 'Sales', 'sales']);
    expect(data.values[0]).toBe(175000);
    expect(data.values[1]).toBe(0); // only an empty salary
  });

  it('groups dates by month in chronological order for line charts', () => {
    const ds = people();
    const data = buildChartData(ds, allRows(ds.rowCount), cfg({ type: 'line', xId: columnId(ds, 'joined'), dateGrouping: 'year' }));
    if (data.kind !== 'category') throw new Error('expected category');
    expect(data.labels).toEqual(['2018', '2019', '2020', '2021', '2022']);
    expect(data.values).toEqual([1, 1, 2, 1, 1]);
  });

  it('folds small slices into Other for pie charts', () => {
    const rows = Array.from({ length: 20 }, (_, i) => `c${i},${i + 1}`).join('\n');
    const ds = csv(`cat,v\n${rows}`);
    const data = buildChartData(ds, allRows(ds.rowCount), cfg({ type: 'pie', xId: columnId(ds, 'cat'), yId: columnId(ds, 'v'), fn: 'sum' }));
    if (data.kind !== 'category') throw new Error('expected category');
    expect(data.labels).toHaveLength(MAX_SLICES);
    expect(data.labels.at(-1)).toMatch(/^Other/);
    expect(data.values.reduce((a, b) => a + b, 0)).toBe(210);
  });

  it('rejects negative values in pie charts and text histograms', () => {
    const ds = csv('k,v\na,-1\nb,2');
    expect(() => buildChartData(ds, allRows(2), cfg({ type: 'pie', xId: columnId(ds, 'k'), yId: columnId(ds, 'v'), fn: 'sum' }))).toThrow(ChartConfigError);
    expect(() => buildChartData(ds, allRows(2), cfg({ type: 'histogram', xId: columnId(ds, 'k') }))).toThrow(/number or date/);
  });

  it('limits categories and reports how many were hidden', () => {
    const ds = csv(`k\n${Array.from({ length: 40 }, (_, i) => `v${i}`).join('\n')}`);
    const data = buildChartData(ds, allRows(ds.rowCount), cfg({ xId: columnId(ds, 'k'), limit: 10 }));
    if (data.kind !== 'category') throw new Error('expected category');
    expect(data.labels).toHaveLength(10);
    expect(data.hiddenCategories).toBe(30);
    expect(data.totalCategories).toBe(40);
  });

  it('respects the filtered rows', () => {
    const ds = people();
    const data = buildChartData(ds, Uint32Array.of(0, 2), cfg({ xId: columnId(ds, 'dept') }));
    if (data.kind !== 'category') throw new Error('expected category');
    expect(data.labels).toEqual(['Sales']);
    expect(data.values).toEqual([2]);
  });

  it('builds scatter points and histograms', () => {
    const ds = people();
    const scatter = buildChartData(ds, allRows(ds.rowCount), cfg({ type: 'scatter', xId: columnId(ds, 'age'), yId: columnId(ds, 'salary') }));
    if (scatter.kind !== 'scatter') throw new Error('expected scatter');
    expect(scatter.points).toHaveLength(4); // rows with both values
    const hist = buildChartData(ds, allRows(ds.rowCount), cfg({ type: 'histogram', xId: columnId(ds, 'age'), bins: 3 }));
    if (hist.kind !== 'histogram') throw new Error('expected histogram');
    expect(hist.bins.reduce((s, b) => s + b.count, 0)).toBe(5);
  });

  it('suggests charts from column types', () => {
    const ds = parseText(createSalesCsv(200)).dataset;
    const suggestions = suggestCharts(ds);
    expect(suggestions.length).toBeGreaterThanOrEqual(3);
    expect(suggestions[0].config.type).toBe('line');
    expect(suggestions[0].title).toBe('Amount over time');
    expect(suggestions.map(s => s.config.type)).toContain('histogram');
  });
});

describe('SQL engine', () => {
  let db: Oo1Db;
  beforeAll(async () => {
    const sqlite3 = await sqlite3InitModule();
    db = new sqlite3.oo1.DB(':memory:', 'c') as unknown as Oo1Db;
    loadTable(db, toPayload(people()));
  });

  it('loads typed columns into the dataset table', () => {
    const r = runQuery(db, 'SELECT typeof(age), typeof(salary), typeof(joined), remote FROM dataset LIMIT 1');
    expect(r.rows[0]).toEqual(['real', 'real', 'text', 1]);
  });

  it('stores nulls as NULL and dates as ISO text', () => {
    const r = runQuery(db, "SELECT COUNT(*) FROM dataset WHERE age IS NULL OR salary IS NULL");
    expect(r.rows[0][0]).toBe(2);
    const d = runQuery(db, "SELECT strftime('%Y', joined) AS y, COUNT(*) FROM dataset GROUP BY y ORDER BY y");
    expect(d.rows.map(r => r[0])).toEqual(['2018', '2019', '2020', '2021', '2022']);
    expect(sqlDate(Date.UTC(2024, 0, 2, 3, 4, 5))).toBe('2024-01-02 03:04:05');
  });

  it('aggregates like the group-by engine', () => {
    const r = runQuery(db, 'SELECT dept, SUM(salary) AS total FROM dataset GROUP BY dept ORDER BY dept');
    expect(r.columns).toEqual(['dept', 'total']);
    expect(r.rows).toContainEqual(['Engineering', 175000]);
  });

  it('runs several statements and reports the last result', () => {
    const r = runQuery(db, "CREATE TEMP TABLE t AS SELECT name FROM dataset WHERE dept = 'Sales'; SELECT COUNT(*) AS n FROM t;");
    expect(r.statements).toBe(2);
    expect(r.rows[0][0]).toBe(2);
  });

  it('truncates very large results but counts every row', () => {
    const r = runQuery(db, 'WITH RECURSIVE s(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM s WHERE x < 50) SELECT x FROM s', 10);
    expect(r.rows).toHaveLength(10);
    expect(r.rowCount).toBe(50);
    expect(r.truncated).toBe(true);
  });

  it('quotes identifiers with spaces and quotes', () => {
    const ds = csv('"Unit ""Price""",qty\n2,3');
    loadTable(db, toPayload(ds));
    const r = runQuery(db, `SELECT ${quoteIdent('Unit "Price"')} * qty AS total FROM dataset`);
    expect(r.rows[0][0]).toBe(6);
    loadTable(db, toPayload(people()));
  });

  it('treats values as data, not SQL', () => {
    const ds = csv(`name\n"x'); DROP TABLE dataset; --"`);
    loadTable(db, toPayload(ds));
    expect(runQuery(db, 'SELECT name FROM dataset').rows[0][0]).toBe("x'); DROP TABLE dataset; --");
    loadTable(db, toPayload(people()));
  });

  it('splits statements without breaking strings or comments', () => {
    expect(splitStatements("SELECT ';'; -- a;b\nSELECT 2; /* ; */")).toEqual(["SELECT ';'", ' -- a;b\nSELECT 2']);
    expect(splitStatements('  ;  ; ')).toEqual([]);
  });

  it('explains common errors', () => {
    expect(explainSqlError('SQLITE_ERROR: sqlite3 result code 1: no such column: price', ['Unit Price', 'qty'])).toMatch(/"Unit Price"/);
    expect(explainSqlError('no such table: people', [])).toMatch(/table named "dataset"/);
    expect(() => runQuery(db, 'SELEC 1')).toThrow(/syntax error/);
    expect(() => runQuery(db, '   ')).toThrow(/Enter a SQL query/);
  });
});
