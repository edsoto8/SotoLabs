import { parseText } from '../../src/core/parser';
import type { Dataset } from '../../src/core/types';

/** Parses CSV text (header row required) into a dataset for tests. */
export function csv(text: string): Dataset {
  return parseText(text.trim(), { header: 'yes', delimiter: ',' }).dataset;
}

export function columnId(dataset: Dataset, name: string): string {
  const column = dataset.columns.find(c => c.name === name);
  if (!column) throw new Error(`No column ${name}`);
  return column.id;
}

export function rawColumn(dataset: Dataset, name: string): readonly string[] {
  return dataset.columns.find(c => c.name === name)!.raw;
}

export const people = () =>
  csv(`
name,dept,age,salary,joined,remote
Ann,Sales,31,"$50,000",2020-03-01,true
Bob,Engineering,45,90000,2018-07-15,false
Cid,Sales,,45000,2021-01-10,true
Dee,Engineering,29,85000,2022-11-30,
Eve,Marketing,38,,2019-05-20,false
Fay,sales,52,62000,2020-03-01,true
`);
