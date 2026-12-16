import { describe, expect, it } from 'vitest';
import { detectDelimiter, detectHeader, parseText, uniqueNames } from '../../src/core/parser';
import { createMessyCsv } from '../../src/samples/samples';

const names = (text: string, opts = {}) => parseText(text, opts).dataset.columns.map(c => c.name);
const col = (text: string, i: number, opts = {}) => parseText(text, opts).dataset.columns[i];

describe('delimiter detection', () => {
  it('detects comma, tab, semicolon and pipe', () => {
    expect(detectDelimiter('a,b,c\n1,2,3\n4,5,6')).toBe(',');
    expect(detectDelimiter('a\tb\tc\n1\t2\t3')).toBe('\t');
    expect(detectDelimiter('a;b;c\n1;2;3\n4;5;6')).toBe(';');
    expect(detectDelimiter('a|b|c\n1|2|3')).toBe('|');
  });

  it('ignores delimiters inside quoted fields', () => {
    const text = 'name;note\n"Smith, John";"a, b, c"\n"Doe, Jane";"d, e"';
    expect(detectDelimiter(text)).toBe(';');
  });

  it('prefers tab for spreadsheet pastes that contain commas in values', () => {
    const text = 'Name\tAmount\nAcme, Inc\t1,200.50\nGlobex\t300';
    expect(detectDelimiter(text)).toBe('\t');
  });
});

describe('parsing', () => {
  it('handles quoted fields, escaped quotes and embedded newlines', () => {
    const result = parseText('id,text\n1,"Hello, ""world"""\n2,"line 1\nline 2"\n');
    const text = result.dataset.columns[1];
    expect(result.dataset.rowCount).toBe(2);
    expect(text.raw).toEqual(['Hello, "world"', 'line 1\nline 2']);
  });

  it('handles CRLF, CR-only and LF line endings', () => {
    for (const nl of ['\r\n', '\n', '\r']) {
      const result = parseText(['a,b', '1,2', '3,4'].join(nl));
      expect(result.dataset.rowCount).toBe(2);
      expect(result.dataset.columns[1].raw).toEqual(['2', '4']);
    }
  });

  it('strips a UTF-8 byte order mark from the first header', () => {
    expect(names('﻿id,name\n1,a')).toEqual(['id', 'name']);
  });

  it('skips blank lines', () => {
    expect(parseText('a,b\n1,2\n\n3,4\n').dataset.rowCount).toBe(2);
  });

  it('pads short rows, widens for long rows and reports malformed rows', () => {
    const result = parseText('a,b,c\n1,2,3\n4,5\n6,7,8,9');
    expect(result.malformedRows).toBe(2);
    expect(result.dataset.columns).toHaveLength(4);
    expect(result.dataset.columns[2].raw).toEqual(['3', '', '8']);
    expect(result.dataset.columns[3].raw).toEqual(['', '', '9']);
    expect(result.warnings.some(w => w.includes('expected 3 fields but found 2'))).toBe(true);
  });

  it('reports unterminated quotes instead of failing', () => {
    const result = parseText('a,b\n1,"unclosed\n2,3');
    expect(result.warnings.length).toBeGreaterThan(0);
  });

  it('creates unique, non-empty column names', () => {
    expect(uniqueNames(['id', '', 'Name', 'name', 'id'])).toEqual(['id', 'Column 2', 'Name', 'name (2)', 'id (2)']);
  });

  it('honours delimiter and header overrides', () => {
    const forced = parseText('a;b\n1;2', { delimiter: ',', header: 'no' });
    expect(forced.dataset.columns).toHaveLength(1);
    expect(forced.dataset.rowCount).toBe(2);
    expect(forced.dataset.columns[0].name).toBe('Column 1');
  });

  it('parses an empty input to an empty dataset', () => {
    const result = parseText('');
    expect(result.dataset.rowCount).toBe(0);
    expect(result.dataset.columns).toHaveLength(0);
  });

  it('parses a header-only file', () => {
    const result = parseText('id,name,amount\n');
    expect(result.dataset.rowCount).toBe(0);
    expect(names('id,name,amount\n')).toEqual(['id', 'name', 'amount']);
  });

  it('recovers from the messy sample', () => {
    const result = parseText(createMessyCsv());
    expect(result.delimiter).toBe(';');
    expect(result.hasHeader).toBe(true);
    expect(result.dataset.rowCount).toBe(9);
    expect(result.malformedRows).toBe(2);
    expect(result.dataset.columns[1].raw[2]).toBe('São Paulo');
    expect(result.dataset.columns[5].raw[3]).toBe('Multi-line\r\ncomment here'); // line break kept as in the file
  });
});

describe('header detection', () => {
  it('detects a header above typed data', () => {
    expect(detectHeader([['name', 'age'], ['Ann', '31'], ['Bob', '42']])).toBe(true);
  });

  it('detects headerless numeric data', () => {
    expect(detectHeader([['1', '2'], ['3', '4']])).toBe(false);
  });

  it('treats a first row repeated in the data as data', () => {
    expect(detectHeader([['red', 'small'], ['blue', 'large'], ['red', 'small']])).toBe(false);
  });

  it('detects a header above all-text data', () => {
    expect(detectHeader([['city', 'country'], ['Paris', 'France'], ['Rome', 'Italy']])).toBe(true);
  });

  it('rejects duplicate or empty header candidates', () => {
    expect(detectHeader([['a', 'a'], ['1', '2']])).toBe(false);
    expect(detectHeader([['a', ''], ['1', '2']])).toBe(false);
  });
});

describe('column types after parsing', () => {
  it('infers types per column', () => {
    const text = 'id,when,flag,label,price\n1,2024-01-05,true,x,$10.50\n2,2024-02-06,false,y,"$1,200"\n';
    const types = parseText(text).dataset.columns.map(c => c.type);
    expect(types).toEqual(['number', 'date', 'boolean', 'text', 'number']);
    expect(Array.from(col(text, 4).num!)).toEqual([10.5, 1200]);
  });
});
