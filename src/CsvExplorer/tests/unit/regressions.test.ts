import { describe, expect, it } from 'vitest';
import { groupBy } from '../../src/core/aggregate';
import { allRows } from '../../src/core/dataset';
import { parseText } from '../../src/core/parser';
import { applyStep, applySteps } from '../../src/core/transform';
import { columnId, csv } from './helpers';

/** Regression tests for issues found in code review. */
describe('review regressions', () => {
  it('splits a column on a large dataset without overflowing the stack', () => {
    const text = 'code\n' + Array.from({ length: 200_000 }, (_, i) => `a-${i}`).join('\n');
    const ds = parseText(text, { header: 'yes', delimiter: ',' }).dataset;
    const out = applyStep(ds, { kind: 'splitColumn', columnId: columnId(ds, 'code'), delimiter: '-', maxParts: 5, keepOriginal: false });
    expect(out.columns.map(c => c.name)).toEqual(['code 1', 'code 2']);
    expect(out.rowCount).toBe(200_000);
  });

  it('never reuses the id of a removed column', () => {
    const ds = csv('a,b,c\n1,2,100\n3,4,1');
    const steps = [
      { kind: 'removeColumns' as const, columnIds: [columnId(ds, 'c')] },
      { kind: 'calculatedColumn' as const, name: 'Total', expression: '[a] + [b]' },
    ];
    const results = applySteps(ds, steps);
    const total = results.at(-1)!.columns.find(c => c.name === 'Total')!;
    expect(ds.columns.map(c => c.id)).not.toContain(total.id);
  });

  it('keeps text that looks like a typed key in its own group', () => {
    const ds = csv('v\n' + Array.from({ length: 99 }, () => '5').join('\n') + '\n#5');
    expect(ds.columns[0].type).toBe('number');
    const { groups } = groupBy(ds, allRows(ds.rowCount), [ds.columns[0].id], [{ columnId: null, fn: 'count' }]);
    expect(groups).toBe(2);
  });

  it('keeps blank values in single-column files but drops blank lines elsewhere', () => {
    expect(parseText('name\nA\n\nB\n\nC\n').dataset.rowCount).toBe(5);
    expect(parseText('a,b\n1,2\n\n3,4\n\n').dataset.rowCount).toBe(2);
    expect(parseText('\n\nname\nA\n').dataset.rowCount).toBe(1);
  });
});

describe('SQL modification detection', () => {
  it('flags statements that change data and ignores read-only queries', async () => {
    const { mayModify } = await import('../../src/sql/engine');
    expect(mayModify('SELECT * FROM dataset')).toBe(false);
    expect(mayModify("SELECT 'drop table' AS note -- delete")).toBe(false);
    expect(mayModify('DELETE FROM dataset WHERE 1')).toBe(true);
    expect(mayModify('SELECT 1; DROP TABLE dataset')).toBe(true);
    expect(mayModify('WITH x AS (SELECT 1) UPDATE dataset SET a = 1')).toBe(true);
  });
});
