import { columnFromValues, newColumnId, rowKey, takeRows, uniqueColumnName } from './dataset';
import { evaluateExpression } from './expression';
import { buildColumn, retypeColumn } from './inference';
import type { Column, DataType, Dataset } from './types';
import { TYPE_LABELS } from './format';

/**
 * Transformation engine. Each step is a pure function Dataset → Dataset; the
 * original import is never modified, and columns a step does not touch are
 * shared with the previous dataset instead of copied.
 */

export type CaseMode = 'upper' | 'lower' | 'title';

export type TransformStep =
  | { kind: 'removeDuplicates'; columnIds?: string[] }
  | { kind: 'removeEmptyRows' }
  | { kind: 'removeColumns'; columnIds: string[] }
  | { kind: 'renameColumn'; columnId: string; name: string }
  | { kind: 'trim'; columnIds: string[] }
  | { kind: 'changeCase'; columnIds: string[]; mode: CaseMode }
  | { kind: 'findReplace'; columnIds: string[]; find: string; replace: string; matchCase: boolean; wholeCell: boolean }
  | { kind: 'changeType'; columnId: string; type: DataType }
  | { kind: 'splitColumn'; columnId: string; delimiter: string; maxParts: number; keepOriginal: boolean }
  | { kind: 'combineColumns'; columnIds: string[]; separator: string; name: string; keepOriginals: boolean }
  | { kind: 'calculatedColumn'; name: string; expression: string }
  | { kind: 'replaceNulls'; columnIds: string[]; value: string };

export type TransformKind = TransformStep['kind'];

export const TRANSFORM_LABELS: Record<TransformKind, string> = {
  removeDuplicates: 'Remove duplicate rows',
  removeEmptyRows: 'Remove empty rows',
  removeColumns: 'Remove columns',
  renameColumn: 'Rename column',
  trim: 'Trim whitespace',
  changeCase: 'Change case',
  findReplace: 'Find and replace',
  changeType: 'Change data type',
  splitColumn: 'Split column',
  combineColumns: 'Combine columns',
  calculatedColumn: 'Calculated column',
  replaceNulls: 'Replace empty values',
};

export class TransformError extends Error {}

function column(dataset: Dataset, id: string): Column {
  const c = dataset.columns.find(col => col.id === id);
  if (!c) throw new TransformError('A column used by this step no longer exists.');
  return c;
}

function names(dataset: Dataset, ids: readonly string[] | undefined): string {
  if (!ids || ids.length === 0) return 'all columns';
  const list = ids.map(id => dataset.columns.find(c => c.id === id)?.name ?? '?');
  return list.length > 3 ? `${list.slice(0, 3).join(', ')} +${list.length - 3}` : list.join(', ');
}

/** One-line description of a step, as shown in the history. */
export function describeStep(step: TransformStep, before: Dataset): string {
  switch (step.kind) {
    case 'removeDuplicates':
      return step.columnIds?.length ? `Remove duplicates by ${names(before, step.columnIds)}` : 'Remove duplicate rows';
    case 'removeEmptyRows':
      return 'Remove empty rows';
    case 'removeColumns':
      return `Remove ${names(before, step.columnIds)}`;
    case 'renameColumn':
      return `Rename ${names(before, [step.columnId])} → ${step.name}`;
    case 'trim':
      return `Trim whitespace in ${names(before, step.columnIds)}`;
    case 'changeCase':
      return `${step.mode === 'upper' ? 'Uppercase' : step.mode === 'lower' ? 'Lowercase' : 'Title case'} ${names(before, step.columnIds)}`;
    case 'findReplace':
      return `Replace "${step.find}" with "${step.replace}" in ${names(before, step.columnIds)}`;
    case 'changeType':
      return `Change ${names(before, [step.columnId])} to ${TYPE_LABELS[step.type]}`;
    case 'splitColumn':
      return `Split ${names(before, [step.columnId])} on "${step.delimiter}"`;
    case 'combineColumns':
      return `Combine ${names(before, step.columnIds)} into ${step.name}`;
    case 'calculatedColumn':
      return `Add ${step.name} = ${step.expression}`;
    case 'replaceNulls':
      return `Fill empty values in ${names(before, step.columnIds)} with "${step.value}"`;
  }
}

/** Rebuilds a column from new text, keeping its id, name and (where possible) its type. */
function rebuildText(col: Column, raw: string[], keepType = true): Column {
  return buildColumn(col.id, col.name, raw, keepType ? { type: col.type, detectedType: col.detectedType, dateOrder: col.dateOrder } : {});
}

function mapText(dataset: Dataset, ids: readonly string[], fn: (value: string, isNull: boolean) => string): Dataset {
  const targets = new Set(ids);
  const columns = dataset.columns.map(col => {
    if (!targets.has(col.id)) return col;
    const raw = col.raw.map((v, i) => fn(v, col.nulls[i] === 1));
    // Text edits may change what a value is (e.g. trimming "  12 "), so re-detect the
    // type, unless the user chose the column's type themselves.
    const userTyped = col.type !== col.detectedType;
    return col.type === 'text' && !userTyped ? buildColumn(col.id, col.name, raw) : rebuildText(col, raw);
  });
  return { ...dataset, columns };
}

function titleCase(s: string): string {
  return s.toLowerCase().replace(/(^|[\s\-_/(])(\p{L})/gu, (_, sep: string, ch: string) => sep + ch.toUpperCase());
}

function escapeRegExp(s: string): string {
  return s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

export function applyStep(dataset: Dataset, step: TransformStep): Dataset {
  switch (step.kind) {
    case 'removeDuplicates': {
      const cols = step.columnIds?.length ? step.columnIds.map(id => column(dataset, id)) : dataset.columns;
      const seen = new Set<string>();
      const keep: number[] = [];
      for (let r = 0; r < dataset.rowCount; r++) {
        const key = rowKey(cols, r);
        if (!seen.has(key)) {
          seen.add(key);
          keep.push(r);
        }
      }
      return keep.length === dataset.rowCount ? dataset : takeRows(dataset, keep);
    }

    case 'removeEmptyRows': {
      const keep: number[] = [];
      for (let r = 0; r < dataset.rowCount; r++) {
        if (dataset.columns.some(c => !c.nulls[r])) keep.push(r);
      }
      return keep.length === dataset.rowCount ? dataset : takeRows(dataset, keep);
    }

    case 'removeColumns': {
      const remove = new Set(step.columnIds);
      return { ...dataset, columns: dataset.columns.filter(c => !remove.has(c.id)) };
    }

    case 'renameColumn': {
      const target = column(dataset, step.columnId);
      const wanted = step.name.trim();
      if (!wanted) throw new TransformError('Enter a column name.');
      const clash = dataset.columns.find(c => c.id !== target.id && c.name.toLowerCase() === wanted.toLowerCase());
      if (clash) throw new TransformError(`A column named "${clash.name}" already exists.`);
      return { ...dataset, columns: dataset.columns.map(c => (c.id === target.id ? { ...c, name: wanted } : c)) };
    }

    case 'trim':
      return mapText(dataset, step.columnIds, v => v.trim().replace(/\s+/g, ' '));

    case 'changeCase': {
      const f = step.mode === 'upper' ? (v: string) => v.toUpperCase() : step.mode === 'lower' ? (v: string) => v.toLowerCase() : titleCase;
      return mapText(dataset, step.columnIds, f);
    }

    case 'findReplace': {
      if (step.find === '') throw new TransformError('Enter the text to find.');
      const flags = step.matchCase ? 'g' : 'gi';
      const pattern = step.wholeCell
        ? new RegExp(`^${escapeRegExp(step.find)}$`, step.matchCase ? '' : 'i')
        : new RegExp(escapeRegExp(step.find), flags);
      return mapText(dataset, step.columnIds, v => {
        if (step.wholeCell) return pattern.test(v.trim()) ? step.replace : v;
        return v.replace(pattern, () => step.replace);
      });
    }

    case 'changeType': {
      const target = column(dataset, step.columnId);
      return { ...dataset, columns: dataset.columns.map(c => (c.id === target.id ? retypeColumn(c, step.type) : c)) };
    }

    case 'splitColumn': {
      const source = column(dataset, step.columnId);
      if (step.delimiter === '') throw new TransformError('Enter the delimiter to split on.');
      const maxParts = Math.max(2, Math.min(50, Math.floor(step.maxParts) || 2));
      const parts: string[][] = source.raw.map((v, i) => {
        if (source.nulls[i]) return [];
        const pieces = v.split(step.delimiter);
        if (pieces.length > maxParts) pieces.splice(maxParts - 1, pieces.length, pieces.slice(maxParts - 1).join(step.delimiter));
        return pieces.map(p => p.trim());
      });
      // A loop, not Math.max(...spread): spreading one argument per row overflows the stack on large data.
      let width = 1;
      for (const p of parts) if (p.length > width) width = p.length;
      const used = new Set<string>();
      let working: Dataset = dataset;
      const newColumns: Column[] = [];
      for (let k = 0; k < width; k++) {
        const id = newColumnId(working, used);
        used.add(id);
        const name = uniqueColumnName(
          { ...working, columns: [...working.columns, ...newColumns] },
          `${source.name} ${k + 1}`,
        );
        newColumns.push(buildColumn(id, name, parts.map(p => p[k] ?? '')));
      }
      const columns: Column[] = [];
      for (const c of dataset.columns) {
        if (c.id === source.id) {
          if (step.keepOriginal) columns.push(c);
          columns.push(...newColumns);
        } else columns.push(c);
      }
      working = { ...dataset, columns };
      return working;
    }

    case 'combineColumns': {
      if (step.columnIds.length < 2) throw new TransformError('Choose at least two columns to combine.');
      const sources = step.columnIds.map(id => column(dataset, id));
      const raw = new Array<string>(dataset.rowCount);
      for (let r = 0; r < dataset.rowCount; r++) {
        raw[r] = sources.filter(c => !c.nulls[r]).map(c => c.raw[r]).join(step.separator);
      }
      const remove = new Set(step.keepOriginals ? [] : step.columnIds);
      const kept = dataset.columns.filter(c => !remove.has(c.id));
      const base: Dataset = { ...dataset, columns: kept };
      const combined = buildColumn(newColumnId(dataset), uniqueColumnName(base, step.name || 'Combined'), raw);
      const insertAt = Math.min(...step.columnIds.map(id => dataset.columns.findIndex(c => c.id === id)));
      const columns = [...kept];
      const position = step.keepOriginals ? insertAt + step.columnIds.length : Math.min(insertAt, columns.length);
      columns.splice(Math.min(position, columns.length), 0, combined);
      return { ...dataset, columns };
    }

    case 'calculatedColumn': {
      const name = step.name.trim();
      if (!name) throw new TransformError('Enter a name for the new column.');
      if (dataset.columns.some(c => c.name.toLowerCase() === name.toLowerCase())) {
        throw new TransformError(`A column named "${name}" already exists.`);
      }
      const { values } = evaluateExpression(step.expression, dataset);
      const added = columnFromValues(newColumnId(dataset), name, values);
      return { ...dataset, columns: [...dataset.columns, added] };
    }

    case 'replaceNulls':
      return mapText(dataset, step.columnIds, (v, isNull) => (isNull ? step.value : v));
  }
}

/** Applies steps in order; returns every intermediate dataset (index 0 = original). */
export function applySteps(original: Dataset, steps: readonly TransformStep[]): Dataset[] {
  const results = [original];
  for (const step of steps) results.push(applyStep(results[results.length - 1], step));
  return results;
}

