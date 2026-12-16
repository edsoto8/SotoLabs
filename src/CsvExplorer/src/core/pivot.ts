import { Accumulator, groupKey, type AggregateFn, AGGREGATE_LABELS } from './aggregate';
import { columnFromValues } from './dataset';
import { buildColumn } from './inference';
import type { CellValue, Column, Dataset } from './types';

/** Pivot engine: cross-tabulates row dimensions × column dimensions with grand totals. */

export interface PivotConfig {
  readonly rowIds: readonly string[];
  readonly columnIds: readonly string[];
  /** Value field; null means "count rows". */
  readonly valueId: string | null;
  readonly fn: AggregateFn;
}

export interface PivotRow {
  /** Display labels of the row dimensions. */
  labels: string[];
  cells: CellValue[];
  total: CellValue;
}

export interface PivotResult {
  rowDimensionNames: string[];
  columnDimensionNames: string[];
  /** One entry per pivot column: the labels of each column dimension. */
  columnLabels: string[][];
  rows: PivotRow[];
  columnTotals: CellValue[];
  grandTotal: CellValue;
  valueLabel: string;
  /** True when there were more column combinations than `maxColumns`. */
  truncatedColumns: boolean;
  totalColumnCombinations: number;
}

export const EMPTY_LABEL = '(empty)';
const SEP = '\u0001';
const collator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

interface KeyInfo {
  labels: string[];
  sortKeys: (number | string)[];
}

function describeKey(columns: Column[], row: number): KeyInfo {
  const labels: string[] = [];
  const sortKeys: (number | string)[] = [];
  for (const column of columns) {
    if (column.nulls[row]) {
      labels.push(EMPTY_LABEL);
      sortKeys.push(Infinity); // empties last
      continue;
    }
    labels.push(column.raw[row]);
    const v = column.num?.[row];
    sortKeys.push(v !== undefined && !Number.isNaN(v) ? v : column.raw[row]);
  }
  return { labels, sortKeys };
}

function compareKeyInfo(a: KeyInfo, b: KeyInfo): number {
  for (let i = 0; i < a.sortKeys.length; i++) {
    const x = a.sortKeys[i];
    const y = b.sortKeys[i];
    let c: number;
    if (typeof x === 'number' && typeof y === 'number') c = x === y ? 0 : x < y ? -1 : 1;
    else if (typeof x === 'number') c = x === Infinity ? 1 : -1;
    else if (typeof y === 'number') c = y === Infinity ? -1 : 1;
    else c = collator.compare(x, y);
    if (c !== 0) return c;
  }
  return 0;
}

export function pivot(dataset: Dataset, rows: ArrayLike<number>, config: PivotConfig, maxColumns = 200): PivotResult {
  const find = (id: string) => dataset.columns.find(c => c.id === id);
  const rowColumns = config.rowIds.map(find).filter((c): c is Column => !!c);
  const colColumns = config.columnIds.map(find).filter((c): c is Column => !!c);
  const valueColumn = config.valueId ? find(config.valueId) ?? null : null;
  const fn = valueColumn ? config.fn : 'count';
  const acc = () => new Accumulator(fn, valueColumn);

  const rowKeys = new Map<string, KeyInfo>();
  const colKeys = new Map<string, KeyInfo>();
  const cells = new Map<string, Accumulator>();
  const rowTotals = new Map<string, Accumulator>();
  const colTotals = new Map<string, Accumulator>();
  const grand = acc();

  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    let rk = '';
    for (const c of rowColumns) rk += groupKey(c, r) + SEP;
    let ck = '';
    for (const c of colColumns) ck += groupKey(c, r) + SEP;

    if (!rowKeys.has(rk)) rowKeys.set(rk, describeKey(rowColumns, r));
    if (!colKeys.has(ck)) colKeys.set(ck, describeKey(colColumns, r));

    const cellKey = rk + '\u0002' + ck;
    let cell = cells.get(cellKey);
    if (!cell) cells.set(cellKey, (cell = acc()));
    cell.add(r);

    let rt = rowTotals.get(rk);
    if (!rt) rowTotals.set(rk, (rt = acc()));
    rt.add(r);

    let ct = colTotals.get(ck);
    if (!ct) colTotals.set(ck, (ct = acc()));
    ct.add(r);

    grand.add(r);
  }

  const sortedRows = [...rowKeys.entries()].sort((a, b) => compareKeyInfo(a[1], b[1]));
  const allCols = [...colKeys.entries()].sort((a, b) => compareKeyInfo(a[1], b[1]));
  const sortedCols = allCols.slice(0, maxColumns);

  const valueLabel = valueColumn
    ? `${fn === 'countDistinct' ? 'Distinct count' : AGGREGATE_LABELS[fn]} of ${valueColumn.name}`
    : 'Count';

  return {
    rowDimensionNames: rowColumns.map(c => c.name),
    columnDimensionNames: colColumns.map(c => c.name),
    columnLabels: sortedCols.map(([, info]) => info.labels),
    rows: sortedRows.map(([rk, info]) => ({
      labels: info.labels,
      cells: sortedCols.map(([ck]) => cells.get(rk + '\u0002' + ck)?.result() ?? null),
      total: rowTotals.get(rk)!.result(),
    })),
    columnTotals: sortedCols.map(([ck]) => colTotals.get(ck)!.result()),
    grandTotal: grand.result(),
    valueLabel,
    truncatedColumns: allCols.length > sortedCols.length,
    totalColumnCombinations: allCols.length,
  };
}

/** Flattens a pivot result into a dataset (for export), including the totals. */
export function pivotToDataset(result: PivotResult): Dataset {
  const hasColumnDims = result.columnDimensionNames.length > 0;
  const rowDimNames = result.rowDimensionNames.length ? result.rowDimensionNames : [''];
  const valueNames = hasColumnDims ? result.columnLabels.map(l => l.join(' / ')) : [];
  const names = [...rowDimNames, ...valueNames, hasColumnDims ? 'Grand total' : result.valueLabel];

  // Make names unique.
  const seen = new Map<string, number>();
  const unique = names.map(n => {
    const base = n || 'Rows';
    const count = seen.get(base.toLowerCase()) ?? 0;
    seen.set(base.toLowerCase(), count + 1);
    return count ? `${base} (${count + 1})` : base;
  });

  const body: CellValue[][] = result.rows.map(row => [
    ...(result.rowDimensionNames.length ? row.labels : ['All']),
    ...(hasColumnDims ? row.cells : []),
    row.total,
  ]);
  body.push([
    'Grand total',
    ...rowDimNames.slice(1).map(() => null),
    ...(hasColumnDims ? result.columnTotals : []),
    result.grandTotal,
  ]);

  const dimCount = rowDimNames.length;
  const columns: Column[] = unique.map((name, c) => {
    const values = body.map(r => r[c] ?? null);
    if (c < dimCount) {
      const raw = values.map(v => (v === null ? '' : String(v)));
      return buildColumn(`p${c}`, name, raw, { type: 'text', detectedType: 'text' });
    }
    return columnFromValues(`p${c}`, name, values);
  });
  return { name: 'Pivot table', columns, rowCount: body.length };
}
