import { describe, expect, it } from 'vitest';
import { groupBy } from '../../src/core/aggregate';
import { pivot, pivotToDataset } from '../../src/core/pivot';
import { datasetOverview, histogram, numericStats, percentile, profileColumn } from '../../src/core/stats';
import { allRows, countDuplicateRows } from '../../src/core/dataset';
import { csv, columnId, people } from './helpers';

const values = (ds: ReturnType<typeof csv>, name: string) => ds.columns.find(c => c.name === name)!.raw;

describe('statistics', () => {
  it('computes numeric statistics', () => {
    const stats = numericStats(Float64Array.from([2, 4, 4, 4, 5, 5, 7, 9]))!;
    expect(stats.sum).toBe(40);
    expect(stats.mean).toBe(5);
    expect(stats.median).toBe(4.5);
    expect(stats.min).toBe(2);
    expect(stats.max).toBe(9);
    expect(stats.stdDev).toBeCloseTo(2.13809, 5); // sample standard deviation
  });

  it('interpolates percentiles like Excel PERCENTILE.INC', () => {
    const sorted = Float64Array.from([1, 2, 3, 4]);
    expect(percentile(sorted, 0)).toBe(1);
    expect(percentile(sorted, 25)).toBe(1.75);
    expect(percentile(sorted, 50)).toBe(2.5);
    expect(percentile(sorted, 100)).toBe(4);
    expect(percentile(Float64Array.from([7]), 90)).toBe(7);
  });

  it('builds histograms that count every value', () => {
    const bins = histogram(Float64Array.from([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]), 5);
    expect(bins).toHaveLength(5);
    expect(bins.reduce((n, b) => n + b.count, 0)).toBe(11);
    expect(histogram(Float64Array.from([3, 3]), 5)).toEqual([{ label: '3', from: 3, to: 3, count: 2 }]);
  });

  it('profiles a numeric column', () => {
    const ds = people();
    const profile = profileColumn(ds.columns.find(c => c.name === 'salary')!);
    expect(profile.type).toBe('number');
    expect(profile.nulls).toBe(1);
    expect(profile.nullPercent).toBeCloseTo(100 / 6);
    expect(profile.unique).toBe(5);
    expect(profile.numeric!.sum).toBe(332000);
    expect(profile.numeric!.median).toBe(62000);
  });

  it('profiles a text column over a subset of rows', () => {
    const ds = people();
    const profile = profileColumn(ds.columns.find(c => c.name === 'dept')!, [0, 1, 2, 5]);
    expect(profile.rows).toBe(4);
    expect(profile.topValues[0]).toEqual({ value: 'Sales', count: 2 });
    expect(profile.unique).toBe(3);
    expect(profile.duplicates).toBe(1);
  });

  it('summarises a dataset', () => {
    const ds = csv('a,b\n1,x\n1,x\n2,\n');
    const overview = datasetOverview(ds, 2);
    expect(overview).toMatchObject({ rows: 3, columns: 2, filteredRows: 2, duplicateRows: 1, missingValues: 1, numericColumns: 1, textColumns: 1 });
    expect(countDuplicateRows(ds, [0, 2])).toBe(0);
  });
});

describe('group by', () => {
  it('groups and aggregates', () => {
    const ds = people();
    const { dataset: result } = groupBy(ds, allRows(ds.rowCount), [columnId(ds, 'dept')], [
      { columnId: null, fn: 'count' },
      { columnId: columnId(ds, 'salary'), fn: 'sum' },
      { columnId: columnId(ds, 'age'), fn: 'avg' },
      { columnId: columnId(ds, 'age'), fn: 'min' },
      { columnId: columnId(ds, 'joined'), fn: 'max' },
      { columnId: columnId(ds, 'name'), fn: 'countDistinct' },
    ]);
    expect(result.columns.map(c => c.name)).toEqual([
      'dept', 'Count', 'Sum of salary', 'Average of age', 'Minimum of age', 'Maximum of joined', 'Distinct of name',
    ]);
    // Groups keep the case of their first value ("Sales"); "sales" is a separate group.
    expect(values(result, 'dept')).toEqual(['Sales', 'Engineering', 'Marketing', 'sales']);
    expect(values(result, 'Count')).toEqual(['2', '2', '1', '1']);
    expect(values(result, 'Sum of salary')).toEqual(['95000', '175000', '0', '62000']);
    expect(values(result, 'Average of age')).toEqual(['31', '37', '38', '52']);
    expect(values(result, 'Maximum of joined')).toEqual(['2021-01-10', '2022-11-30', '2019-05-20', '2020-03-01']);
    expect(result.columns.find(c => c.name === 'Count')!.type).toBe('number');
  });

  it('groups by several columns and treats empty values as a group', () => {
    const ds = csv('a,b,v\nx,1,10\nx,1,5\nx,,1\ny,2,3');
    const { dataset: result, groups } = groupBy(ds, allRows(4), [columnId(ds, 'a'), columnId(ds, 'b')], [{ columnId: columnId(ds, 'v'), fn: 'sum' }]);
    expect(groups).toBe(3);
    expect(values(result, 'Sum of v')).toEqual(['15', '1', '3']);
    expect(result.columns[1].nulls[1]).toBe(1);
  });

  it('returns one overall row without group columns', () => {
    const ds = people();
    const { dataset: result } = groupBy(ds, allRows(ds.rowCount), [], [{ columnId: null, fn: 'count' }]);
    expect(values(result, 'Count')).toEqual(['6']);
  });
});

describe('pivot', () => {
  const ds = csv(`
region,year,amount
North,2023,10
North,2024,20
South,2023,5
North,2023,15
South,,7
`);

  it('cross-tabulates with row, column and grand totals', () => {
    const result = pivot(ds, allRows(ds.rowCount), {
      rowIds: [columnId(ds, 'region')],
      columnIds: [columnId(ds, 'year')],
      valueId: columnId(ds, 'amount'),
      fn: 'sum',
    });
    expect(result.columnLabels).toEqual([['2023'], ['2024'], ['(empty)']]);
    expect(result.rows.map(r => r.labels[0])).toEqual(['North', 'South']);
    expect(result.rows[0].cells).toEqual([25, 20, null]);
    expect(result.rows[1].cells).toEqual([5, null, 7]);
    expect(result.rows.map(r => r.total)).toEqual([45, 12]);
    expect(result.columnTotals).toEqual([30, 20, 7]);
    expect(result.grandTotal).toBe(57);
  });

  it('computes averages for totals from the underlying rows', () => {
    const result = pivot(ds, allRows(ds.rowCount), {
      rowIds: [columnId(ds, 'region')],
      columnIds: [],
      valueId: columnId(ds, 'amount'),
      fn: 'avg',
    });
    expect(result.rows.map(r => r.total)).toEqual([15, 6]);
    expect(result.grandTotal).toBeCloseTo(57 / 5);
  });

  it('counts rows without a value field and flattens for export', () => {
    const result = pivot(ds, allRows(ds.rowCount), { rowIds: [columnId(ds, 'region')], columnIds: [columnId(ds, 'year')], valueId: null, fn: 'sum' });
    expect(result.grandTotal).toBe(5);
    const flat = pivotToDataset(result);
    expect(flat.columns.map(c => c.name)).toEqual(['region', '2023', '2024', '(empty)', 'Grand total']);
    expect(flat.rowCount).toBe(3);
    expect(values(flat, 'region')).toEqual(['North', 'South', 'Grand total']);
    expect(values(flat, 'Grand total')).toEqual(['3', '2', '5']);
  });

  it('limits the number of pivot columns', () => {
    const result = pivot(ds, allRows(ds.rowCount), { rowIds: [], columnIds: [columnId(ds, 'amount')], valueId: null, fn: 'count' }, 2);
    expect(result.columnLabels).toHaveLength(2);
    expect(result.truncatedColumns).toBe(true);
    expect(result.totalColumnCombinations).toBe(5);
  });
});
