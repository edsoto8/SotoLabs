import { columnFromValues } from './dataset';
import { buildColumn } from './inference';
import type { CellValue, Column, Dataset } from './types';

/** Aggregation engine: group rows by one or more columns and aggregate values. */

export type AggregateFn = 'count' | 'countDistinct' | 'sum' | 'avg' | 'min' | 'max';

export const AGGREGATE_LABELS: Record<AggregateFn, string> = {
  count: 'Count',
  countDistinct: 'Distinct count',
  sum: 'Sum',
  avg: 'Average',
  min: 'Minimum',
  max: 'Maximum',
};

export const AGGREGATE_FNS: readonly AggregateFn[] = ['count', 'countDistinct', 'sum', 'avg', 'min', 'max'];

/** Sum and average only make sense for numbers (and booleans, counting trues). */
export function aggregateApplies(fn: AggregateFn, column: Column | null): boolean {
  if (!column) return fn === 'count';
  if (fn === 'sum' || fn === 'avg') return column.type === 'number' || column.type === 'boolean';
  return true;
}

/** Running accumulator for one aggregate over a group of rows. */
export class Accumulator {
  /** Rows seen (including empty values). */
  rows = 0;
  /** Non-empty values seen. */
  count = 0;
  private sum = 0;
  private numeric = 0;
  private min = Infinity;
  private max = -Infinity;
  private minText: string | null = null;
  private maxText: string | null = null;
  private distinct: Set<string | number> | null = null;

  constructor(
    private readonly fn: AggregateFn,
    private readonly column: Column | null,
  ) {
    if (fn === 'countDistinct') this.distinct = new Set();
  }

  add(row: number): void {
    this.rows++;
    const column = this.column;
    if (!column) return;
    if (column.nulls[row]) return;
    this.count++;

    switch (this.fn) {
      case 'countDistinct': {
        const v = column.num?.[row];
        this.distinct!.add(v !== undefined && !Number.isNaN(v) ? v : column.raw[row]);
        return;
      }
      case 'count':
        return;
    }

    if (column.num) {
      const v = column.num[row];
      if (Number.isNaN(v)) return;
      this.numeric++;
      this.sum += v;
      if (v < this.min) this.min = v;
      if (v > this.max) this.max = v;
    } else {
      const text = column.raw[row];
      if (this.minText === null || textCollator.compare(text, this.minText) < 0) this.minText = text;
      if (this.maxText === null || textCollator.compare(text, this.maxText) > 0) this.maxText = text;
    }
  }

  /** The aggregate's value (a Date for min/max of a date column). */
  result(): CellValue {
    const column = this.column;
    switch (this.fn) {
      case 'count':
        return column ? this.count : this.rows;
      case 'countDistinct':
        return this.distinct!.size;
      case 'sum':
        return column?.num && column.type !== 'date' ? this.sum : null;
      case 'avg':
        return column?.num && column.type !== 'date' && this.numeric > 0 ? this.sum / this.numeric : null;
      case 'min':
      case 'max': {
        if (column?.num) {
          if (this.numeric === 0) return null;
          const v = this.fn === 'min' ? this.min : this.max;
          if (column.type === 'date') return new Date(v);
          if (column.type === 'boolean') return v === 1;
          return v;
        }
        return this.fn === 'min' ? this.minText : this.maxText;
      }
    }
  }
}

export interface Aggregation {
  /** null = count rows. */
  readonly columnId: string | null;
  readonly fn: AggregateFn;
}

export function aggregationName(dataset: Dataset, agg: Aggregation): string {
  const column = agg.columnId ? dataset.columns.find(c => c.id === agg.columnId) : null;
  if (!column) return 'Count';
  const label = agg.fn === 'countDistinct' ? 'Distinct' : AGGREGATE_LABELS[agg.fn];
  return `${label} of ${column.name}`;
}

const SEP = '\u0001';
const textCollator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

/** Text that identifies a cell's group (typed values are normalised, so 1 and 1.0 group together). */
export function groupKey(column: Column, row: number): string {
  if (column.nulls[row]) return '\u0000';
  const v = column.num?.[row];
  // Typed values and text get different prefixes so the text "#5" never groups with the number 5.
  return v !== undefined && !Number.isNaN(v) ? `#${v}` : `'${column.raw[row]}`;
}

export interface GroupByResult {
  dataset: Dataset;
  groups: number;
}

/**
 * Groups `rows` by `groupColumnIds` and computes the aggregations. Without group
 * columns, everything is one group (overall totals).
 */
export function groupBy(
  dataset: Dataset,
  rows: ArrayLike<number>,
  groupColumnIds: readonly string[],
  aggregations: readonly Aggregation[],
): GroupByResult {
  const groupColumns = groupColumnIds
    .map(id => dataset.columns.find(c => c.id === id))
    .filter((c): c is Column => c !== undefined);
  const aggColumns = aggregations.map(a => (a.columnId ? dataset.columns.find(c => c.id === a.columnId) ?? null : null));

  const groups = new Map<string, { firstRow: number; accs: Accumulator[] }>();
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    let key = '';
    for (let g = 0; g < groupColumns.length; g++) key += groupKey(groupColumns[g], r) + SEP;
    let group = groups.get(key);
    if (!group) {
      group = { firstRow: r, accs: aggregations.map((a, k) => new Accumulator(a.fn, aggColumns[k])) };
      groups.set(key, group);
    }
    for (let k = 0; k < group.accs.length; k++) group.accs[k].add(r);
  }

  const entries = [...groups.values()];
  const columns: Column[] = [];
  groupColumns.forEach((column, g) => {
    // Show each group's value as it appeared in the data (first row of the group).
    const raw = entries.map(e => column.raw[e.firstRow]);
    const nulls = Uint8Array.from(entries, e => column.nulls[e.firstRow]);
    columns.push(
      buildColumn(`g${g}`, column.name, raw, {
        type: column.type,
        detectedType: column.detectedType,
        dateOrder: column.dateOrder,
        nulls,
      }),
    );
  });

  const usedNames = new Set(columns.map(c => c.name.toLowerCase()));
  aggregations.forEach((agg, k) => {
    let name = aggregationName(dataset, agg);
    let n = 2;
    const base = name;
    while (usedNames.has(name.toLowerCase())) name = `${base} (${n++})`;
    usedNames.add(name.toLowerCase());
    columns.push(columnFromValues(`a${k}`, name, entries.map(e => e.accs[k].result())));
  });

  return { dataset: { name: 'Group by results', columns, rowCount: entries.length }, groups: entries.length };
}
