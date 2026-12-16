import { Accumulator, AGGREGATE_LABELS, aggregateApplies, groupKey, type AggregateFn } from './aggregate';
import { formatDate, formatNumber } from './format';
import { histogram, type Bin } from './stats';
import type { Column, Dataset } from './types';

/** Chart engine: turns a chart configuration into plain series data (no drawing). */

export type ChartType = 'bar' | 'hbar' | 'line' | 'pie' | 'donut' | 'scatter' | 'histogram';

export const CHART_TYPES: { type: ChartType; label: string }[] = [
  { type: 'bar', label: 'Bar' },
  { type: 'hbar', label: 'Horizontal bar' },
  { type: 'line', label: 'Line' },
  { type: 'pie', label: 'Pie' },
  { type: 'donut', label: 'Donut' },
  { type: 'scatter', label: 'Scatter' },
  { type: 'histogram', label: 'Histogram' },
];

export type DateGrouping = 'day' | 'month' | 'quarter' | 'year';
export type CategorySort = 'value-desc' | 'value-asc' | 'label';

export interface ChartConfig {
  type: ChartType;
  /** Category (bar/line/pie), x axis (scatter) or the measured column (histogram). */
  xId: string | null;
  /** Value column; null = count rows. Scatter: y axis. */
  yId: string | null;
  fn: AggregateFn;
  dateGrouping: DateGrouping;
  sort: CategorySort;
  /** Max categories (bar/line); the rest fold into "Other" for pie/donut. */
  limit: number;
  bins: number;
}

export const DEFAULT_CHART: ChartConfig = {
  type: 'bar',
  xId: null,
  yId: null,
  fn: 'count',
  dateGrouping: 'month',
  sort: 'value-desc',
  limit: 25,
  bins: 20,
};

/** Pie and donut charts show at most this many slices (the rest become "Other"). */
export const MAX_SLICES = 7;
/** Scatter plots draw at most this many points (an even sample of the rows). */
export const MAX_SCATTER_POINTS = 5000;

export type ChartData =
  | {
      kind: 'category';
      labels: string[];
      values: number[];
      valueLabel: string;
      categoryLabel: string;
      /** Number of categories before truncation. */
      totalCategories: number;
      /** Categories folded into "Other" (pie/donut) or dropped (bar/line). */
      hiddenCategories: number;
    }
  | { kind: 'scatter'; points: { x: number; y: number }[]; xLabel: string; yLabel: string; xIsDate: boolean; sampled: boolean; totalPoints: number }
  | { kind: 'histogram'; bins: Bin[]; label: string; isDate: boolean };

export class ChartConfigError extends Error {}

const collator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

function dateBucket(ms: number, grouping: DateGrouping): { key: number; label: string } {
  const d = new Date(ms);
  const y = d.getUTCFullYear();
  const m = d.getUTCMonth();
  switch (grouping) {
    case 'year':
      return { key: Date.UTC(y, 0, 1), label: String(y) };
    case 'quarter': {
      const q = Math.floor(m / 3);
      return { key: Date.UTC(y, q * 3, 1), label: `${y} Q${q + 1}` };
    }
    case 'month':
      return { key: Date.UTC(y, m, 1), label: `${y}-${String(m + 1).padStart(2, '0')}` };
    default:
      return { key: Date.UTC(y, m, d.getUTCDate()), label: formatDate(Date.UTC(y, m, d.getUTCDate())) };
  }
}

function numericValue(v: unknown): number {
  if (typeof v === 'number') return v;
  if (typeof v === 'boolean') return v ? 1 : 0;
  if (v instanceof Date) return v.getTime();
  return NaN;
}

function categoryData(rows: ArrayLike<number>, config: ChartConfig, x: Column, y: Column | null): ChartData {
  const fn: AggregateFn = y && aggregateApplies(config.fn, y) ? config.fn : y ? 'count' : 'count';
  if (y && (fn === 'min' || fn === 'max') && y.type === 'text') {
    throw new ChartConfigError(`${AGGREGATE_LABELS[fn]} of a text column cannot be charted. Choose a number column or another aggregation.`);
  }
  const groups = new Map<string, { label: string; sortKey: number | string; acc: Accumulator }>();
  const isDate = x.type === 'date' && x.num !== null;
  for (let i = 0; i < rows.length; i++) {
    const r = rows[i];
    let key: string;
    let label: string;
    let sortKey: number | string;
    if (x.nulls[r]) {
      key = '\u0000';
      label = '(empty)';
      sortKey = Infinity;
    } else if (isDate && !Number.isNaN(x.num![r])) {
      const b = dateBucket(x.num![r], config.dateGrouping);
      key = `#${b.key}`;
      label = b.label;
      sortKey = b.key;
    } else {
      key = groupKey(x, r);
      label = x.raw[r];
      const v = x.num?.[r];
      sortKey = v !== undefined && !Number.isNaN(v) ? v : label;
    }
    let g = groups.get(key);
    if (!g) {
      g = { label, sortKey, acc: new Accumulator(fn, y) };
      groups.set(key, g);
    }
    g.acc.add(r);
  }

  let entries = [...groups.values()].map(g => ({ label: g.label, sortKey: g.sortKey, value: numericValue(g.acc.result()) }));
  const byLabel = (a: (typeof entries)[0], b: (typeof entries)[0]) => {
    const x1 = a.sortKey;
    const x2 = b.sortKey;
    if (typeof x1 === 'number' && typeof x2 === 'number') return x1 - x2 || 0;
    if (typeof x1 === 'number') return x1 === Infinity ? 1 : -1;
    if (typeof x2 === 'number') return x2 === Infinity ? -1 : 1;
    return collator.compare(x1, x2);
  };
  const valueOf = (e: (typeof entries)[0]) => (Number.isNaN(e.value) ? -Infinity : e.value);
  // Line charts follow the category order; the others honour the chosen sort.
  const sort = config.type === 'line' ? 'label' : config.sort;
  if (sort === 'label') entries.sort(byLabel);
  else if (sort === 'value-asc') entries.sort((a, b) => valueOf(a) - valueOf(b) || byLabel(a, b));
  else entries.sort((a, b) => valueOf(b) - valueOf(a) || byLabel(a, b));

  const totalCategories = entries.length;
  let hiddenCategories = 0;
  if (config.type === 'pie' || config.type === 'donut') {
    if (entries.some(e => e.value < 0)) {
      throw new ChartConfigError('Pie and donut charts cannot show negative values. Use a bar chart instead.');
    }
    // Slices are always the largest values; the remainder folds into "Other".
    entries.sort((a, b) => valueOf(b) - valueOf(a) || byLabel(a, b));
    if (entries.length > MAX_SLICES) {
      const rest = entries.slice(MAX_SLICES - 1);
      hiddenCategories = rest.length;
      const canSum = fn === 'count' || fn === 'sum' || fn === 'countDistinct';
      entries = entries.slice(0, MAX_SLICES - 1);
      if (canSum) entries.push({ label: `Other (${rest.length})`, sortKey: Infinity, value: rest.reduce((s, e) => s + (Number.isNaN(e.value) ? 0 : e.value), 0) });
    }
  } else if (entries.length > config.limit) {
    hiddenCategories = entries.length - config.limit;
    entries = entries.slice(0, config.limit);
  }

  const valueLabel = y ? `${fn === 'countDistinct' ? 'Distinct count' : AGGREGATE_LABELS[fn]} of ${y.name}` : 'Count of rows';
  return {
    kind: 'category',
    labels: entries.map(e => e.label),
    values: entries.map(e => e.value),
    valueLabel,
    categoryLabel: isDate ? `${x.name} (by ${config.dateGrouping})` : x.name,
    totalCategories,
    hiddenCategories,
  };
}

export function buildChartData(dataset: Dataset, rows: ArrayLike<number>, config: ChartConfig): ChartData {
  const find = (id: string | null) => (id ? dataset.columns.find(c => c.id === id) ?? null : null);
  const x = find(config.xId);
  const y = find(config.yId);
  if (!x) throw new ChartConfigError('Choose a column for the chart.');

  if (config.type === 'histogram') {
    if (!x.num || x.type === 'boolean' || x.type === 'text') throw new ChartConfigError('A histogram needs a number or date column.');
    const values: number[] = [];
    for (let i = 0; i < rows.length; i++) {
      const v = x.num[rows[i]];
      if (!Number.isNaN(v)) values.push(v);
    }
    const isDate = x.type === 'date';
    return { kind: 'histogram', bins: histogram(Float64Array.from(values), config.bins, isDate ? formatDate : formatNumber), label: x.name, isDate };
  }

  if (config.type === 'scatter') {
    if (!y) throw new ChartConfigError('Choose a column for the vertical axis.');
    if (!x.num || !y.num || x.type === 'text' || y.type === 'text') throw new ChartConfigError('A scatter plot needs two number (or date) columns.');
    const valid: number[] = [];
    for (let i = 0; i < rows.length; i++) {
      const r = rows[i];
      if (!Number.isNaN(x.num[r]) && !Number.isNaN(y.num[r])) valid.push(r);
    }
    const step = Math.max(1, valid.length / MAX_SCATTER_POINTS);
    const points: { x: number; y: number }[] = [];
    for (let i = 0; i < valid.length && points.length < MAX_SCATTER_POINTS; i += step) {
      const r = valid[Math.floor(i)];
      points.push({ x: x.num[r], y: y.num[r] });
    }
    return { kind: 'scatter', points, xLabel: x.name, yLabel: y.name, xIsDate: x.type === 'date', sampled: valid.length > points.length, totalPoints: valid.length };
  }

  return categoryData(rows, config, x, y);
}

export interface ChartSuggestion {
  title: string;
  config: ChartConfig;
}

function distinctCount(column: Column, limit: number): number {
  const seen = new Set<string>();
  const n = Math.min(column.raw.length, 20_000);
  for (let i = 0; i < n; i++) {
    if (column.nulls[i]) continue;
    seen.add(column.raw[i]);
    if (seen.size > limit) break;
  }
  return seen.size;
}

/** Suggests useful charts from the column types and cardinalities. */
export function suggestCharts(dataset: Dataset, max = 5): ChartSuggestion[] {
  const out: ChartSuggestion[] = [];
  const numbers = dataset.columns.filter(c => c.type === 'number');
  const dates = dataset.columns.filter(c => c.type === 'date');
  const categories = dataset.columns.filter(c => (c.type === 'text' || c.type === 'boolean') && distinctCount(c, 30) <= 30 && distinctCount(c, 30) > 1);
  const MEASURE_WORDS = ['amount', 'total', 'revenue', 'sales', 'salary', 'value', 'cost', 'price'];
  const measure =
    MEASURE_WORDS.map(word => numbers.find(c => c.name.toLowerCase().includes(word))).find(c => c !== undefined) ?? numbers[0];

  if (dates[0] && measure) {
    out.push({
      title: `${measure.name} over time`,
      config: { ...DEFAULT_CHART, type: 'line', xId: dates[0].id, yId: measure.id, fn: 'sum', dateGrouping: 'month', sort: 'label' },
    });
  }
  if (categories[0] && measure) {
    out.push({ title: `${measure.name} by ${categories[0].name}`, config: { ...DEFAULT_CHART, type: 'bar', xId: categories[0].id, yId: measure.id, fn: 'sum' } });
  }
  const smallCategory = categories.find(c => distinctCount(c, 8) <= 8);
  if (smallCategory) {
    out.push({ title: `Share of rows by ${smallCategory.name}`, config: { ...DEFAULT_CHART, type: 'donut', xId: smallCategory.id, yId: null, fn: 'count' } });
  }
  if (measure) out.push({ title: `Distribution of ${measure.name}`, config: { ...DEFAULT_CHART, type: 'histogram', xId: measure.id } });
  if (numbers.length >= 2) {
    const other = numbers.find(c => c !== measure)!;
    out.push({ title: `${other.name} vs ${measure!.name}`, config: { ...DEFAULT_CHART, type: 'scatter', xId: other.id, yId: measure!.id } });
  }
  if (categories[1]) {
    out.push({ title: `Rows by ${categories[1].name}`, config: { ...DEFAULT_CHART, type: 'hbar', xId: categories[1].id, yId: null, fn: 'count' } });
  }
  if (out.length === 0 && dataset.columns[0]) {
    out.push({ title: `Rows by ${dataset.columns[0].name}`, config: { ...DEFAULT_CHART, type: 'bar', xId: dataset.columns[0].id } });
  }
  return out.slice(0, max);
}
