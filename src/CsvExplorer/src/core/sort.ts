import type { Column, Dataset, SortSpec } from './types';

/**
 * Sorting engine: stable multi-column sort over row indices.
 *
 * Text is ranked once (distinct values sorted, then every row gets its rank) so
 * the row sort itself only compares numbers. Empty values always sort last.
 */

const collator = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

/** Above this many distinct values, plain code-unit order is used for speed. */
const COLLATOR_LIMIT = 100_000;

const rankCache = new WeakMap<Column, Float64Array>();

/** Sort key per row for a text column: its rank among the distinct values (NaN for empty). */
export function textRanks(column: Column): Float64Array {
  const cached = rankCache.get(column);
  if (cached) return cached;

  const { raw, nulls } = column;
  const distinct = new Map<string, number>();
  for (let i = 0; i < raw.length; i++) {
    if (!nulls[i] && !distinct.has(raw[i])) distinct.set(raw[i], 0);
  }
  const values = [...distinct.keys()];
  let same: (a: string, b: string) => boolean;
  if (values.length <= COLLATOR_LIMIT) {
    values.sort((a, b) => collator.compare(a, b) || (a < b ? -1 : a > b ? 1 : 0));
    same = (a, b) => collator.compare(a, b) === 0;
  } else {
    const lowered = values.map(v => [v.toLowerCase(), v] as const);
    lowered.sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : a[1] < b[1] ? -1 : a[1] > b[1] ? 1 : 0));
    lowered.forEach(([, v], i) => (values[i] = v));
    same = (a, b) => a.toLowerCase() === b.toLowerCase();
  }

  // Values that compare as equal ("Sales" / "sales") share a rank, so the next
  // sort key decides between them.
  let rank = 0;
  values.forEach((v, i) => {
    if (i > 0 && !same(values[i - 1], v)) rank++;
    distinct.set(v, rank);
  });

  const ranks = new Float64Array(raw.length);
  for (let i = 0; i < raw.length; i++) ranks[i] = nulls[i] ? NaN : distinct.get(raw[i])!;
  rankCache.set(column, ranks);
  return ranks;
}

/** Numeric sort key for any column type (NaN = empty or invalid). */
export function sortKeys(column: Column): Float64Array {
  return column.num ?? textRanks(column);
}

/** Compares two keys with empties last regardless of direction. */
function compareKeys(a: number, b: number, dir: number): number {
  const aNaN = a !== a;
  const bNaN = b !== b;
  if (aNaN || bNaN) return aNaN === bNaN ? 0 : aNaN ? 1 : -1;
  return a < b ? -dir : a > b ? dir : 0;
}

/** Returns a new array with `rows` ordered by `specs` (stable). */
export function sortRows(dataset: Dataset, rows: Uint32Array, specs: readonly SortSpec[]): Uint32Array {
  const keys: { k: Float64Array; dir: number }[] = [];
  for (const spec of specs) {
    const column = dataset.columns.find(c => c.id === spec.columnId);
    if (column) keys.push({ k: sortKeys(column), dir: spec.direction === 'desc' ? -1 : 1 });
  }
  const sorted = rows.slice();
  if (keys.length === 0) return sorted;

  if (keys.length === 1) {
    const { k, dir } = keys[0];
    return sorted.sort((a, b) => compareKeys(k[a], k[b], dir) || a - b);
  }

  return sorted.sort((a, b) => {
    for (let i = 0; i < keys.length; i++) {
      const { k, dir } = keys[i];
      const c = compareKeys(k[a], k[b], dir);
      if (c !== 0) return c;
    }
    return a - b;
  });
}

/**
 * Next sort model after clicking a column header: cycles asc → desc → none.
 * With `additive` (Shift+click) the column is added to / updated in a multi-sort.
 */
export function toggleSort(current: readonly SortSpec[], columnId: string, additive: boolean): SortSpec[] {
  const existing = current.find(s => s.columnId === columnId);
  const next: SortSpec | null = !existing
    ? { columnId, direction: 'asc' }
    : existing.direction === 'asc'
      ? { columnId, direction: 'desc' }
      : null;

  if (!additive) return next ? [next] : [];
  if (!existing) return [...current, next!];
  return next ? current.map(s => (s.columnId === columnId ? next : s)) : current.filter(s => s.columnId !== columnId);
}
