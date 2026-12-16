import { describe, expect, it } from 'vitest';
import {
  buildColumn,
  detectDateOrder,
  inferType,
  computeNulls,
  isNullToken,
  parseBoolean,
  parseDate,
  parseNumber,
  retypeColumn,
} from '../../src/core/inference';

const typeOf = (values: string[]) => inferType(values, computeNulls(values)).type;

describe('parseNumber', () => {
  it.each([
    ['42', 42],
    ['-3.5', -3.5],
    ['+7', 7],
    ['1,234.56', 1234.56],
    ['$1,200', 1200],
    ['-$5.25', -5.25],
    ['€99', 99],
    ['10 €', 10],
    ['(45.10)', -45.1],
    ['1e6', 1e6],
    ['2.5E-3', 0.0025],
    ['12%', 0.12],
    ['.5', 0.5],
    ['  7  ', 7],
  ])('parses %s', (input, expected) => {
    expect(parseNumber(input)).toBeCloseTo(expected, 10);
  });

  it.each(['', 'abc', '1,2', '12,34,5', '1.2.3', '$', '--5', '5-', '1 000', 'Infinity', 'NaN', '0x1F'])(
    'rejects %j',
    input => {
      expect(Number.isNaN(parseNumber(input))).toBe(true);
    },
  );
});

describe('parseBoolean', () => {
  it('recognises boolean words in any case', () => {
    expect(parseBoolean('TRUE')).toBe(1);
    expect(parseBoolean('no')).toBe(0);
    expect(parseBoolean('Y')).toBe(1);
    expect(Number.isNaN(parseBoolean('1'))).toBe(true);
    expect(Number.isNaN(parseBoolean('maybe'))).toBe(true);
  });
});

describe('parseDate', () => {
  const utc = (y: number, m: number, d: number, h = 0, mi = 0, s = 0) => Date.UTC(y, m - 1, d, h, mi, s);

  it.each([
    ['2024-01-15', utc(2024, 1, 15)],
    ['2024-1-5', utc(2024, 1, 5)],
    ['2024-01-15T10:30:00Z', utc(2024, 1, 15, 10, 30)],
    ['2024-01-15 10:30', utc(2024, 1, 15, 10, 30)],
    ['2024-01-15T10:30:00+02:00', utc(2024, 1, 15, 8, 30)],
    ['2024/01/15', utc(2024, 1, 15)],
    ['01/15/2024', utc(2024, 1, 15)],
    ['1/5/24', utc(2024, 1, 5)],
    ['Jan 15, 2024', utc(2024, 1, 15)],
    ['January 15 2024', utc(2024, 1, 15)],
    ['15 Jan 2024', utc(2024, 1, 15)],
    ['15-Jan-24', utc(2024, 1, 15)],
    ['Mon, 15 Jan 2024', utc(2024, 1, 15)],
    ['3/4/2024 2:05 PM', utc(2024, 3, 4, 14, 5)],
  ])('parses %s', (input, expected) => {
    expect(parseDate(input, 'MDY')).toBe(expected);
  });

  it('uses the day-first order when asked', () => {
    expect(parseDate('03/04/2024', 'DMY')).toBe(utc(2024, 4, 3));
  });

  it.each(['2024-02-30', '13/13/2024', '2024', '20240115', 'hello', '12:30', '2024-13-01', '31/04/2024'])(
    'rejects %s',
    input => {
      expect(Number.isNaN(parseDate(input, 'DMY'))).toBe(true);
    },
  );

  it('detects day-first numeric dates', () => {
    expect(detectDateOrder(['25/12/2024', '01/02/2024'])).toBe('DMY');
    expect(detectDateOrder(['12/25/2024', '01/02/2024'])).toBe('MDY');
  });
});

describe('nulls', () => {
  it('treats empty and common null tokens as null', () => {
    for (const v of ['', '   ', 'NULL', 'null', 'N/A', '#N/A', 'NaN', 'nil']) expect(isNullToken(v)).toBe(true);
    for (const v of ['0', 'none', 'NA', '-', 'nullable']) expect(isNullToken(v)).toBe(false);
  });
});

describe('inferType', () => {
  it('detects numbers, dates, booleans and text', () => {
    expect(typeOf(['1', '2.5', '-3', ''])).toBe('number');
    expect(typeOf(['2024-01-01', '2024-02-01', 'NULL'])).toBe('date');
    expect(typeOf(['yes', 'no', 'Yes'])).toBe('boolean');
    expect(typeOf(['a', 'b', '3'])).toBe('text');
  });

  it('keeps codes with leading zeros and long ids as text', () => {
    expect(typeOf(['00123', '00456', '00789'])).toBe('text');
    expect(typeOf(['1234567890123456', '1234567890123457'])).toBe('text');
  });

  it('treats an all-empty column as text', () => {
    expect(typeOf(['', 'NULL', ''])).toBe('text');
  });

  it('tolerates a small share of unparseable values in large numeric columns', () => {
    const values = Array.from({ length: 200 }, (_, i) => String(i));
    values[10] = 'unknown';
    const column = buildColumn('c0', 'n', values);
    expect(column.type).toBe('number');
    expect(column.invalid).toBe(1);
    expect(Number.isNaN(column.num![10])).toBe(true);
  });
});

describe('retypeColumn', () => {
  it('re-parses raw text with the new type and keeps the detected type', () => {
    const column = buildColumn('c0', 'zip', ['00501', '02134', '10001']);
    expect(column.type).toBe('text');
    const asNumber = retypeColumn(column, 'number');
    expect(asNumber.type).toBe('number');
    expect(asNumber.detectedType).toBe('text');
    expect(Array.from(asNumber.num!)).toEqual([501, 2134, 10001]);
    expect(asNumber.raw).toBe(column.raw);
  });
});
