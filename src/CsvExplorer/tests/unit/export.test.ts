import { describe, expect, it } from 'vitest';
import { crc32, exportDataset, sanitizeForSpreadsheet, toDelimited, toJson, toXlsx } from '../../src/core/export';
import { parseText } from '../../src/core/parser';
import { createMessyCsv, createSalesCsv } from '../../src/samples/samples';
import { csv, columnId } from './helpers';

describe('CSV / TSV export', () => {
  it('quotes fields that need it', () => {
    const ds = parseText('a,b\n"x, y","say ""hi"""\n"multi\nline", padded ', { header: 'yes' }).dataset;
    expect(toDelimited(ds, ',')).toBe('a,b\r\n"x, y","say ""hi"""\r\n"multi\nline"," padded "\r\n');
  });

  it('round-trips data through export and re-import', () => {
    const original = parseText(createSalesCsv(300)).dataset;
    for (const delimiter of [',', '\t']) {
      const again = parseText(toDelimited(original, delimiter)).dataset;
      expect(again.rowCount).toBe(original.rowCount);
      expect(again.columns.map(c => c.name)).toEqual(original.columns.map(c => c.name));
      original.columns.forEach((c, i) => expect(again.columns[i].raw).toEqual(c.raw));
      expect(again.columns.map(c => c.type)).toEqual(original.columns.map(c => c.type));
    }
  });

  it('exports selected rows and columns in the given order', () => {
    const ds = csv('a,b,c\n1,2,3\n4,5,6\n7,8,9');
    const text = toDelimited(ds, ',', { rows: [2, 0], columnIds: [columnId(ds, 'c'), columnId(ds, 'a')] });
    expect(text).toBe('c,a\r\n9,7\r\n3,1\r\n');
  });

  it('keeps null tokens as they were in the original text', () => {
    // In a one-column file the blank line is an empty value, and it is kept.
    const ds = csv('a\nNULL\n\n1');
    expect(toDelimited(ds, ',')).toBe('a\r\nNULL\r\n\r\n1\r\n');
  });
});

describe('spreadsheet-safe export', () => {
  it('neutralises formula-like values but keeps numbers', () => {
    expect(sanitizeForSpreadsheet('=1+1')).toBe("'=1+1");
    expect(sanitizeForSpreadsheet('+SUM(A1)')).toBe("'+SUM(A1)");
    expect(sanitizeForSpreadsheet('@cmd')).toBe("'@cmd");
    expect(sanitizeForSpreadsheet('-2+3')).toBe("'-2+3");
    expect(sanitizeForSpreadsheet('\t=x')).toBe("'\t=x");
    expect(sanitizeForSpreadsheet('-5')).toBe('-5');
    expect(sanitizeForSpreadsheet('+1.5')).toBe('+1.5');
    expect(sanitizeForSpreadsheet('hello = world')).toBe('hello = world');
  });

  it('applies to the messy sample\'s HYPERLINK value only in safe mode', () => {
    const ds = parseText(createMessyCsv()).dataset;
    expect(toDelimited(ds, ',', { safe: true })).toContain(`"'=HYPERLINK(""http://example.com"")"`);
    expect(toDelimited(ds, ',', { safe: false })).toContain(`"=HYPERLINK(""http://example.com"")"`);
  });
});

describe('JSON export', () => {
  it('writes typed values and nulls', () => {
    const ds = csv('name,n,ok,when\nAnn,1.5,true,2024-01-02\nBob,,false,');
    expect(JSON.parse(toJson(ds))).toEqual([
      { name: 'Ann', n: 1.5, ok: true, when: '2024-01-02' },
      { name: 'Bob', n: null, ok: false, when: null },
    ]);
  });

  it('is safe with column names like __proto__', () => {
    const ds = csv('__proto__,constructor\n1,2');
    const parsed = JSON.parse(toJson(ds));
    expect(Object.keys(parsed[0])).toEqual(['__proto__', 'constructor']);
  });
});

describe('XLSX export', () => {
  it('produces a valid ZIP with the workbook parts', () => {
    const ds = csv('name,amount,ok\nAnn,1.5,true\n"<b>&",2,false');
    const bytes = toXlsx(ds);
    expect(bytes[0]).toBe(0x50); // "PK"
    expect(bytes[1]).toBe(0x4b);
    const text = new TextDecoder().decode(bytes);
    expect(text).toContain('xl/worksheets/sheet1.xml');
    expect(text).toContain('<c r="B2"><v>1.5</v></c>');
    expect(text).toContain('<c r="C3" t="b"><v>0</v></c>');
    expect(text).toContain('&lt;b&gt;&amp;');
    expect(exportDataset(ds, 'xlsx')).toBeInstanceOf(Uint8Array);
  });

  it('computes CRC-32 correctly', () => {
    expect(crc32(new TextEncoder().encode('123456789'))).toBe(0xcbf43926);
  });
});
