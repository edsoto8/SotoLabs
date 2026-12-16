import { countDuplicateRows, countMissing, estimateCsvSize } from './dataset';
import { formatDate, formatNumber } from './format';
import type { Column, DataType, Dataset } from './types';

/** Statistics engine: dataset overview and per-column profiles. */

export interface DatasetOverview {
  rows: number;
  columns: number;
  filteredRows: number;
  duplicateRows: number;
  missingValues: number;
  missingPercent: number;
  numericColumns: number;
  textColumns: number;
  dateColumns: number;
  booleanColumns: number;
  estimatedBytes: number;
}

export function datasetOverview(dataset: Dataset, filteredRows: number): DatasetOverview {
  const count = (type: DataType) => dataset.columns.filter(c => c.type === type).length;
  const missing = countMissing(dataset);
  const cells = dataset.rowCount * dataset.columns.length;
  return {
    rows: dataset.rowCount,
    columns: dataset.columns.length,
    filteredRows,
    duplicateRows: countDuplicateRows(dataset),
    missingValues: missing,
    missingPercent: cells ? (missing / cells) * 100 : 0,
    numericColumns: count('number'),
    textColumns: count('text'),
    dateColumns: count('date'),
    booleanColumns: count('boolean'),
    estimatedBytes: estimateCsvSize(dataset),
  };
}

export interface FrequentValue {
  value: string;
  count: number;
}

export interface Bin {
  label: string;
  from: number;
  to: number;
  count: number;
}

export interface NumericStats {
  sum: number;
  mean: number;
  median: number;
  min: number;
  max: number;
  /** Sample standard deviation (n − 1). */
  stdDev: number;
  variance: number;
  percentiles: { p: number; value: number }[];
}

export interface ColumnProfile {
  columnId: string;
  name: string;
  type: DataType;
  detectedType: DataType;
  rows: number;
  nonNull: number;
  nulls: number;
  nullPercent: number;
  /** Non-null values that do not parse as the column type. */
  invalid: number;
  unique: number;
  /** Non-null values that repeat a value seen before (nonNull − unique). */
  duplicates: number;
  topValues: FrequentValue[];
  /** Histogram (numbers, dates) or category counts (text, booleans). */
  distribution: Bin[];
  numeric?: NumericStats;
  dateRange?: { min: string; max: string };
  textLength?: { min: number; max: number; mean: number };
}

export const PERCENTILES = [1, 5, 10, 25, 50, 75, 90, 95, 99];

/** Percentile with linear interpolation (same as Excel PERCENTILE.INC / NumPy default). */
export function percentile(sorted: Float64Array | number[], p: number): number {
  const n = sorted.length;
  if (n === 0) return NaN;
  if (n === 1) return sorted[0];
  const rank = (p / 100) * (n - 1);
  const lo = Math.floor(rank);
  const hi = Math.ceil(rank);
  return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
}

export function numericStats(values: Float64Array): NumericStats | undefined {
  const n = values.length;
  if (n === 0) return undefined;
  const sorted = values.slice().sort();
  let sum = 0;
  for (let i = 0; i < n; i++) sum += values[i];
  const mean = sum / n;
  // Two-pass variance for numerical stability.
  let sq = 0;
  for (let i = 0; i < n; i++) sq += (values[i] - mean) ** 2;
  const variance = n > 1 ? sq / (n - 1) : 0;
  return {
    sum,
    mean,
    median: percentile(sorted, 50),
    min: sorted[0],
    max: sorted[n - 1],
    stdDev: Math.sqrt(variance),
    variance,
    percentiles: PERCENTILES.map(p => ({ p, value: percentile(sorted, p) })),
  };
}

/** Equal-width histogram over `values` (which must be finite). */
export function histogram(values: Float64Array, binCount: number, labelFor: (v: number) => string = formatNumber): Bin[] {
  if (values.length === 0) return [];
  let min = Infinity;
  let max = -Infinity;
  for (let i = 0; i < values.length; i++) {
    if (values[i] < min) min = values[i];
    if (values[i] > max) max = values[i];
  }
  if (min === max) return [{ label: labelFor(min), from: min, to: max, count: values.length }];

  const bins = Math.max(1, Math.min(binCount, values.length));
  const width = (max - min) / bins;
  const counts = new Array<number>(bins).fill(0);
  for (let i = 0; i < values.length; i++) {
    const b = Math.min(bins - 1, Math.floor((values[i] - min) / width));
    counts[b]++;
  }
  return counts.map((count, b) => {
    const from = min + b * width;
    const to = b === bins - 1 ? max : min + (b + 1) * width;
    return { label: `${labelFor(from)} – ${labelFor(to)}`, from, to, count };
  });
}

function rowCountOf(column: Column, rows?: ArrayLike<number>) {
  return rows ? rows.length : column.raw.length;
}

/** Profiles a column over all rows, or only over `rows` (e.g. the filtered rows). */
export function profileColumn(column: Column, rows?: ArrayLike<number>, topN = 10, bins = 20): ColumnProfile {
  const total = rowCountOf(column, rows);
  const counts = new Map<string, number>();
  const numbers: number[] = [];
  let nulls = 0;
  let invalid = 0;
  let lenMin = Infinity;
  let lenMax = 0;
  let lenSum = 0;

  for (let i = 0; i < total; i++) {
    const r = rows ? rows[i] : i;
    if (column.nulls[r]) {
      nulls++;
      continue;
    }
    const raw = column.raw[r];
    let key = raw;
    if (column.num) {
      const v = column.num[r];
      if (Number.isNaN(v)) invalid++;
      else {
        numbers.push(v);
        key =
          column.type === 'number' ? formatNumber(v) : column.type === 'date' ? formatDate(v) : v ? 'true' : 'false';
      }
    } else {
      const len = raw.length;
      if (len < lenMin) lenMin = len;
      if (len > lenMax) lenMax = len;
      lenSum += len;
    }
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }

  const nonNull = total - nulls;
  const topValues = [...counts.entries()]
    .sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1))
    .slice(0, topN)
    .map(([value, count]) => ({ value, count }));

  const profile: ColumnProfile = {
    columnId: column.id,
    name: column.name,
    type: column.type,
    detectedType: column.detectedType,
    rows: total,
    nonNull,
    nulls,
    nullPercent: total ? (nulls / total) * 100 : 0,
    invalid,
    unique: counts.size,
    duplicates: nonNull - counts.size,
    topValues,
    distribution: [],
  };

  const typed = Float64Array.from(numbers);
  if (column.type === 'number') {
    profile.numeric = numericStats(typed);
    profile.distribution = histogram(typed, bins);
  } else if (column.type === 'date') {
    if (typed.length) {
      const sorted = typed.slice().sort();
      profile.dateRange = { min: formatDate(sorted[0]), max: formatDate(sorted[sorted.length - 1]) };
    }
    profile.distribution = histogram(typed, bins, v => formatDate(Math.round(v)).slice(0, 10));
  } else {
    profile.distribution = topValues.map(t => ({ label: t.value, from: 0, to: 0, count: t.count }));
    if (column.type === 'text' && nonNull > 0) {
      profile.textLength = { min: lenMin, max: lenMax, mean: lenSum / nonNull };
    }
  }
  return profile;
}
