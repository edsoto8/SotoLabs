import { describe, expect, it } from 'vitest';
import { applyFilters, describeCondition, operatorsFor, type FilterModel } from '../../src/core/filter';
import { sortRows, toggleSort } from '../../src/core/sort';
import { allRows } from '../../src/core/dataset';
import { csv, columnId, people } from './helpers';

const namesOf = (ds = people(), rows: ArrayLike<number>) => Array.from(rows, r => ds.columns[0].raw[r]);

function run(model: Partial<FilterModel>, search?: string) {
  const ds = people();
  const rows = applyFilters(ds, { logic: 'and', conditions: [], ...model }, { search });
  return namesOf(ds, rows);
}

describe('filters', () => {
  const ds = people();
  const id = (n: string) => columnId(ds, n);

  it('text operators are case-insensitive', () => {
    expect(run({ conditions: [{ id: '1', columnId: id('dept'), operator: 'equals', value: 'SALES' }] })).toEqual(['Ann', 'Cid', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('dept'), operator: 'contains', value: 'eer' }] })).toEqual(['Bob', 'Dee']);
    expect(run({ conditions: [{ id: '1', columnId: id('dept'), operator: 'notContains', value: 'sales' }] })).toEqual(['Bob', 'Dee', 'Eve']);
    expect(run({ conditions: [{ id: '1', columnId: id('name'), operator: 'startsWith', value: 'd' }] })).toEqual(['Dee']);
    expect(run({ conditions: [{ id: '1', columnId: id('name'), operator: 'endsWith', value: 'e' }] })).toEqual(['Dee', 'Eve']);
  });

  it('number operators', () => {
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'gt', value: '40' }] })).toEqual(['Bob', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'lt', value: '31' }] })).toEqual(['Dee']);
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'eq', value: '31' }] })).toEqual(['Ann']);
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'between', value: '38', value2: '30' }] })).toEqual(['Ann', 'Eve']);
    // Currency-formatted values compare numerically.
    expect(run({ conditions: [{ id: '1', columnId: id('salary'), operator: 'gte', value: '62,000' }] })).toEqual(['Bob', 'Dee', 'Fay']);
  });

  it('date operators work on whole days', () => {
    expect(run({ conditions: [{ id: '1', columnId: id('joined'), operator: 'on', value: '2020-03-01' }] })).toEqual(['Ann', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('joined'), operator: 'before', value: '2019-05-20' }] })).toEqual(['Bob']);
    expect(run({ conditions: [{ id: '1', columnId: id('joined'), operator: 'after', value: '2021-01-10' }] })).toEqual(['Dee']);
    expect(
      run({ conditions: [{ id: '1', columnId: id('joined'), operator: 'dateBetween', value: '2019-05-20', value2: '2020-03-01' }] }),
    ).toEqual(['Ann', 'Eve', 'Fay']);
  });

  it('empty, boolean and value-set operators', () => {
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'isEmpty' }] })).toEqual(['Cid']);
    expect(run({ conditions: [{ id: '1', columnId: id('salary'), operator: 'isNotEmpty' }] })).toEqual(['Ann', 'Bob', 'Cid', 'Dee', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('remote'), operator: 'isTrue' }] })).toEqual(['Ann', 'Cid', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('dept'), operator: 'in', values: ['Marketing', 'sales'] }] })).toEqual(['Eve', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('remote'), operator: 'in', values: [''] }] })).toEqual(['Dee']);
  });

  it('combines conditions with AND / OR', () => {
    const conditions = [
      { id: '1', columnId: id('dept'), operator: 'equals' as const, value: 'sales' },
      { id: '2', columnId: id('age'), operator: 'gt' as const, value: '40' },
    ];
    expect(run({ logic: 'and', conditions })).toEqual(['Fay']);
    expect(run({ logic: 'or', conditions })).toEqual(['Ann', 'Bob', 'Cid', 'Fay']);
  });

  it('ignores incomplete conditions', () => {
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'gt', value: '' }] })).toHaveLength(6);
    expect(run({ conditions: [{ id: '1', columnId: 'missing', operator: 'isEmpty' }] })).toHaveLength(6);
  });

  it('global search matches any column and combines with filters', () => {
    expect(run({}, 'ENGIN')).toEqual(['Bob', 'Dee']);
    expect(run({}, '2020-03')).toEqual(['Ann', 'Fay']);
    expect(run({ conditions: [{ id: '1', columnId: id('age'), operator: 'gt', value: '40' }] }, 'sales')).toEqual(['Fay']);
  });

  it('offers operators by type and describes conditions', () => {
    expect(operatorsFor('number').map(o => o.operator)).toContain('between');
    expect(operatorsFor('date').map(o => o.operator)).toContain('on');
    expect(operatorsFor('text').map(o => o.operator)).toContain('startsWith');
    expect(describeCondition(ds, { id: '1', columnId: id('age'), operator: 'between', value: '1', value2: '2' })).toBe('age between 1 and 2');
  });
});

describe('sorting', () => {
  it('sorts numbers with empty values last in both directions', () => {
    const ds = people();
    const age = columnId(ds, 'age');
    expect(namesOf(ds, sortRows(ds, allRows(ds.rowCount), [{ columnId: age, direction: 'asc' }]))).toEqual(['Dee', 'Ann', 'Eve', 'Bob', 'Fay', 'Cid']);
    expect(namesOf(ds, sortRows(ds, allRows(ds.rowCount), [{ columnId: age, direction: 'desc' }]))).toEqual(['Fay', 'Bob', 'Eve', 'Ann', 'Dee', 'Cid']);
  });

  it('sorts text naturally and case-insensitively, and dates chronologically', () => {
    const ds = csv('v,d\nitem10,2024-01-02\nItem2,2023-12-31\nitem1,2024-01-01\napple,');
    const v = columnId(ds, 'v');
    const d = columnId(ds, 'd');
    expect(Array.from(sortRows(ds, allRows(4), [{ columnId: v, direction: 'asc' }]), r => ds.columns[0].raw[r])).toEqual([
      'apple', 'item1', 'Item2', 'item10',
    ]);
    expect(Array.from(sortRows(ds, allRows(4), [{ columnId: d, direction: 'asc' }]))).toEqual([1, 2, 0, 3]);
  });

  it('sorts by several columns and is stable', () => {
    const ds = people();
    const rows = sortRows(ds, allRows(ds.rowCount), [
      { columnId: columnId(ds, 'dept'), direction: 'asc' },
      { columnId: columnId(ds, 'age'), direction: 'desc' },
    ]);
    // "Sales" and "sales" compare equal, so age decides; Cid (no age) goes last in the group.
    expect(namesOf(ds, rows)).toEqual(['Bob', 'Dee', 'Eve', 'Fay', 'Ann', 'Cid']);
  });

  it('sorts only the given rows', () => {
    const ds = people();
    const rows = sortRows(ds, Uint32Array.from([4, 0, 2]), [{ columnId: columnId(ds, 'name'), direction: 'desc' }]);
    expect(Array.from(rows)).toEqual([4, 2, 0]);
  });

  it('cycles header clicks and supports additive multi-sort', () => {
    let sort = toggleSort([], 'a', false);
    expect(sort).toEqual([{ columnId: 'a', direction: 'asc' }]);
    sort = toggleSort(sort, 'a', false);
    expect(sort).toEqual([{ columnId: 'a', direction: 'desc' }]);
    sort = toggleSort(sort, 'b', true);
    expect(sort).toEqual([{ columnId: 'a', direction: 'desc' }, { columnId: 'b', direction: 'asc' }]);
    sort = toggleSort(sort, 'a', true);
    expect(sort).toEqual([{ columnId: 'b', direction: 'asc' }]);
    expect(toggleSort(sort, 'c', false)).toEqual([{ columnId: 'c', direction: 'asc' }]);
  });
});
