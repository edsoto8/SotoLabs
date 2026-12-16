import { parseDate, parseNumber } from './inference';
import type { Column, DataType, Dataset } from './types';

/** Filter engine: typed column conditions combined with AND / OR, plus global search. */

export type FilterOperator =
  | 'contains' | 'notContains' | 'equals' | 'notEquals' | 'startsWith' | 'endsWith'
  | 'eq' | 'neq' | 'gt' | 'gte' | 'lt' | 'lte' | 'between'
  | 'on' | 'before' | 'after' | 'dateBetween'
  | 'isTrue' | 'isFalse'
  | 'isEmpty' | 'isNotEmpty' | 'in';

export interface FilterCondition {
  readonly id: string;
  readonly columnId: string;
  readonly operator: FilterOperator;
  readonly value?: string;
  readonly value2?: string;
  /** For `in`: the selected distinct values ('' stands for empty). */
  readonly values?: readonly string[];
}

export type FilterLogic = 'and' | 'or';

export interface FilterModel {
  readonly logic: FilterLogic;
  readonly conditions: readonly FilterCondition[];
}

export const EMPTY_FILTERS: FilterModel = { logic: 'and', conditions: [] };

export interface OperatorInfo {
  readonly operator: FilterOperator;
  readonly label: string;
  /** Number of value inputs the operator needs. */
  readonly arity: 0 | 1 | 2 | 'set';
}

const TEXT_OPS: OperatorInfo[] = [
  { operator: 'contains', label: 'contains', arity: 1 },
  { operator: 'notContains', label: 'does not contain', arity: 1 },
  { operator: 'equals', label: 'equals', arity: 1 },
  { operator: 'notEquals', label: 'does not equal', arity: 1 },
  { operator: 'startsWith', label: 'starts with', arity: 1 },
  { operator: 'endsWith', label: 'ends with', arity: 1 },
];
const NUMBER_OPS: OperatorInfo[] = [
  { operator: 'eq', label: '=', arity: 1 },
  { operator: 'neq', label: '≠', arity: 1 },
  { operator: 'gt', label: '>', arity: 1 },
  { operator: 'gte', label: '≥', arity: 1 },
  { operator: 'lt', label: '<', arity: 1 },
  { operator: 'lte', label: '≤', arity: 1 },
  { operator: 'between', label: 'between', arity: 2 },
];
const DATE_OPS: OperatorInfo[] = [
  { operator: 'on', label: 'on', arity: 1 },
  { operator: 'before', label: 'before', arity: 1 },
  { operator: 'after', label: 'after', arity: 1 },
  { operator: 'dateBetween', label: 'between', arity: 2 },
];
const BOOLEAN_OPS: OperatorInfo[] = [
  { operator: 'isTrue', label: 'is true', arity: 0 },
  { operator: 'isFalse', label: 'is false', arity: 0 },
];
const GENERAL_OPS: OperatorInfo[] = [
  { operator: 'in', label: 'is one of…', arity: 'set' },
  { operator: 'isEmpty', label: 'is empty', arity: 0 },
  { operator: 'isNotEmpty', label: 'is not empty', arity: 0 },
];

export function operatorsFor(type: DataType): OperatorInfo[] {
  switch (type) {
    case 'number':
      return [...NUMBER_OPS, ...GENERAL_OPS];
    case 'date':
      return [...DATE_OPS, ...GENERAL_OPS];
    case 'boolean':
      return [...BOOLEAN_OPS, ...GENERAL_OPS];
    default:
      return [...TEXT_OPS, ...GENERAL_OPS];
  }
}

export function operatorInfo(operator: FilterOperator): OperatorInfo {
  return [...TEXT_OPS, ...NUMBER_OPS, ...DATE_OPS, ...BOOLEAN_OPS, ...GENERAL_OPS].find(o => o.operator === operator)!;
}

export function defaultOperator(type: DataType): FilterOperator {
  return operatorsFor(type)[0].operator;
}

// Lower-cased copies of text are cached per column so repeated searches stay fast.
const lowerCache = new WeakMap<Column, string[]>();

export function lowerValues(column: Column): string[] {
  let lower = lowerCache.get(column);
  if (!lower) {
    lower = column.raw.map(v => v.toLowerCase());
    lowerCache.set(column, lower);
  }
  return lower;
}

const DAY = 86_400_000;

function parseFilterDate(value: string | undefined): number {
  if (value === undefined || value.trim() === '') return NaN;
  const ymd = parseDate(value, 'YMD');
  return Number.isNaN(ymd) ? parseDate(value, 'MDY') : ymd;
}

function startOfDay(ms: number): number {
  return Math.floor(ms / DAY) * DAY;
}

type Predicate = (row: number) => boolean;

/** Compiles a condition into a row predicate; null when the condition is incomplete. */
export function compileCondition(dataset: Dataset, condition: FilterCondition): Predicate | null {
  const column = dataset.columns.find(c => c.id === condition.columnId);
  if (!column) return null;
  const { nulls, num } = column;
  const op = condition.operator;
  const value = condition.value ?? '';

  switch (op) {
    case 'isEmpty':
      return r => nulls[r] === 1;
    case 'isNotEmpty':
      return r => nulls[r] === 0;
    case 'in': {
      const set = new Set((condition.values ?? []).map(v => v.trim()));
      if (set.size === 0) return null;
      const includeEmpty = set.has('');
      return r => (nulls[r] ? includeEmpty : set.has(column.raw[r].trim()));
    }
    case 'isTrue':
    case 'isFalse': {
      if (!num) return null;
      const want = op === 'isTrue' ? 1 : 0;
      return r => num[r] === want;
    }
  }

  if (op === 'contains' || op === 'notContains' || op === 'equals' || op === 'notEquals' || op === 'startsWith' || op === 'endsWith') {
    if (value === '') return null;
    const needle = value.toLowerCase();
    const lower = lowerValues(column);
    switch (op) {
      case 'contains':
        return r => !nulls[r] && lower[r].includes(needle);
      case 'notContains':
        return r => nulls[r] === 1 || !lower[r].includes(needle);
      case 'equals':
        return r => !nulls[r] && lower[r].trim() === needle.trim();
      case 'notEquals':
        return r => nulls[r] === 1 || lower[r].trim() !== needle.trim();
      case 'startsWith':
        return r => !nulls[r] && lower[r].trimStart().startsWith(needle);
      default:
        return r => !nulls[r] && lower[r].trimEnd().endsWith(needle);
    }
  }

  if (!num) return null;

  if (op === 'on' || op === 'before' || op === 'after' || op === 'dateBetween') {
    const a = parseFilterDate(condition.value);
    if (Number.isNaN(a)) return null;
    const dayA = startOfDay(a);
    switch (op) {
      case 'on':
        return r => num[r] >= dayA && num[r] < dayA + DAY;
      case 'before':
        return r => num[r] < dayA;
      case 'after':
        return r => num[r] >= dayA + DAY;
      default: {
        const b = parseFilterDate(condition.value2);
        if (Number.isNaN(b)) return null;
        const lo = Math.min(dayA, startOfDay(b));
        const hi = Math.max(dayA, startOfDay(b)) + DAY;
        return r => num[r] >= lo && num[r] < hi;
      }
    }
  }

  const a = parseNumber(value);
  if (Number.isNaN(a)) return null;
  switch (op) {
    case 'eq':
      return r => num[r] === a;
    case 'neq':
      return r => !Number.isNaN(num[r]) && num[r] !== a;
    case 'gt':
      return r => num[r] > a;
    case 'gte':
      return r => num[r] >= a;
    case 'lt':
      return r => num[r] < a;
    case 'lte':
      return r => num[r] <= a;
    case 'between': {
      const b = parseNumber(condition.value2 ?? '');
      if (Number.isNaN(b)) return null;
      const lo = Math.min(a, b);
      const hi = Math.max(a, b);
      return r => num[r] >= lo && num[r] <= hi;
    }
    default:
      return null;
  }
}

/** Conditions that will actually be applied (complete and referring to existing columns). */
export function activeConditions(dataset: Dataset, model: FilterModel): FilterCondition[] {
  return model.conditions.filter(c => compileCondition(dataset, c) !== null);
}

export interface FilterOptions {
  /** Global search text (case-insensitive substring). */
  search?: string;
  /** Columns the search looks in; defaults to all. */
  searchColumnIds?: readonly string[];
  /** Restrict to these rows (defaults to all rows). */
  rows?: ArrayLike<number>;
}

/** Rows (in original order) that pass the filters and the search. */
export function applyFilters(dataset: Dataset, model: FilterModel, options: FilterOptions = {}): Uint32Array {
  const predicates = model.conditions
    .map(c => compileCondition(dataset, c))
    .filter((p): p is Predicate => p !== null);

  const search = (options.search ?? '').trim().toLowerCase();
  const searchColumns = search
    ? dataset.columns.filter(c => !options.searchColumnIds || options.searchColumnIds.includes(c.id))
    : [];
  const searchArrays = searchColumns.map(c => ({ lower: lowerValues(c), nulls: c.nulls }));

  const total = options.rows ? options.rows.length : dataset.rowCount;
  const out = new Uint32Array(total);
  let count = 0;
  const isAnd = model.logic !== 'or';

  for (let i = 0; i < total; i++) {
    const r = options.rows ? options.rows[i] : i;

    if (predicates.length > 0) {
      let pass: boolean;
      if (isAnd) {
        pass = true;
        for (let p = 0; p < predicates.length; p++) {
          if (!predicates[p](r)) {
            pass = false;
            break;
          }
        }
      } else {
        pass = false;
        for (let p = 0; p < predicates.length; p++) {
          if (predicates[p](r)) {
            pass = true;
            break;
          }
        }
      }
      if (!pass) continue;
    }

    if (search) {
      let found = false;
      for (let s = 0; s < searchArrays.length; s++) {
        const { lower, nulls } = searchArrays[s];
        if (!nulls[r] && lower[r].includes(search)) {
          found = true;
          break;
        }
      }
      if (!found) continue;
    }

    out[count++] = r;
  }
  return out.slice(0, count);
}

/** Short description of a condition, e.g. `Amount > 1000`. */
export function describeCondition(dataset: Dataset, condition: FilterCondition): string {
  const column = dataset.columns.find(c => c.id === condition.columnId);
  const name = column?.name ?? '?';
  const info = operatorInfo(condition.operator);
  if (info.arity === 0) return `${name} ${info.label}`;
  if (info.arity === 'set') {
    const values = (condition.values ?? []).map(v => (v === '' ? '(empty)' : v));
    const shown = values.slice(0, 3).join(', ') + (values.length > 3 ? ` +${values.length - 3}` : '');
    return `${name} in (${shown})`;
  }
  if (info.arity === 2) return `${name} ${info.label} ${condition.value ?? ''} and ${condition.value2 ?? ''}`;
  return `${name} ${info.label} ${condition.value ?? ''}`;
}
