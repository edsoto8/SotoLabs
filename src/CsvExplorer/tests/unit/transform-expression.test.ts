import { describe, expect, it } from 'vitest';
import { applyStep, applySteps, describeStep, TransformError } from '../../src/core/transform';
import { compileExpression, evaluateExpression, ExpressionError, parseExpression } from '../../src/core/expression';
import { csv, columnId, people, rawColumn } from './helpers';

const evalAll = (expr: string, ds = people()) => evaluateExpression(expr, ds).values;

describe('expressions', () => {
  it('does arithmetic with precedence and parentheses', () => {
    const ds = csv('a,b\n2,3');
    expect(evalAll('a + b * 2', ds)).toEqual([8]);
    expect(evalAll('(a + b) * 2', ds)).toEqual([10]);
    expect(evalAll('-a ^ 2', ds)).toEqual([-4]);
    expect(evalAll('b % a', ds)).toEqual([1]);
    expect(evalAll('a / 0', ds)).toEqual([null]);
  });

  it('references columns by bare name or [bracketed name], case-insensitively', () => {
    const ds = csv('Unit Price,Qty\n2.5,4');
    expect(evalAll('[Unit Price] * qty', ds)).toEqual([10]);
  });

  it('handles text, comparisons and logic', () => {
    expect(evalAll('IF(age >= 40, "senior", "junior")')).toEqual(['junior', 'senior', 'junior', 'junior', 'junior', 'senior']);
    expect(evalAll('UPPER(LEFT(name, 2)) & "-" & dept')[0]).toBe('AN-Sales');
    expect(evalAll('dept = "sales" AND NOT remote')).toEqual([false, false, false, false, false, false]);
    expect(evalAll('dept = "sales" OR age > 50')).toEqual([true, false, true, false, false, true]);
    expect(evalAll("'it''s'", csv('a\n1'))).toEqual(["it's"]);
  });

  it('treats empty values as null', () => {
    expect(evalAll('age + 1')[2]).toBeNull();
    expect(evalAll('COALESCE(age, 0)')[2]).toBe(0);
    expect(evalAll('ISNULL(salary)')[4]).toBe(true);
  });

  it('supports date functions and date arithmetic', () => {
    expect(evalAll('YEAR(joined)')).toEqual([2020, 2018, 2021, 2022, 2019, 2020]);
    expect(evalAll('MONTH(joined)')[0]).toBe(3);
    expect(evalAll('DATEDIFF(joined, DATE(2020, 1, 1))')[0]).toBe(60);
    expect((evalAll('joined + 1')[0] as Date).toISOString().slice(0, 10)).toBe('2020-03-02');
  });

  it('rounds and converts', () => {
    const ds = csv('x\n2.345');
    expect(evalAll('ROUND(x, 2)', ds)).toEqual([2.35]);
    expect(evalAll('ROUND(1.005, 2)', ds)).toEqual([1.01]);
    expect(evalAll('NUMBER("1,200") + 1', ds)).toEqual([1201]);
    expect(evalAll('LEN(TEXT(x))', ds)).toEqual([5]);
  });

  it('reports helpful errors', () => {
    const ds = people();
    expect(() => compileExpression('agee + 1', ds)).toThrow(/Unknown column "agee".*Did you mean \[age\]/);
    expect(() => compileExpression('SUMM(age)', ds)).toThrow(/Unknown function SUMM/);
    expect(() => compileExpression('ROUND()', ds)).toThrow(/ROUND expects/);
    expect(() => compileExpression('(age + 1', ds)).toThrow(/Missing "\)"/);
    expect(() => compileExpression('"abc', ds)).toThrow(/Unterminated/);
    expect(() => compileExpression('age age', ds)).toThrow(ExpressionError);
    expect(() => compileExpression('', ds)).toThrow(/Enter an expression/);
  });

  it('cannot reach JavaScript internals', () => {
    const ds = people();
    for (const attack of ['constructor', 'CONSTRUCTOR("return 1")', '__proto__', 'toString()', 'name.constructor']) {
      expect(() => compileExpression(attack, ds)).toThrow(ExpressionError);
    }
    // Text that looks like code is just text.
    expect(evalAll('"alert(1)"', csv('a\n1'))).toEqual(['alert(1)']);
  });

  it('limits length and nesting', () => {
    expect(() => parseExpression('1+'.repeat(1500) + '1')).toThrow(/limited/);
    expect(() => parseExpression('('.repeat(150) + '1' + ')'.repeat(150))).toThrow(/nested too deeply/);
  });
});

describe('transformations', () => {
  it('removes duplicate and empty rows', () => {
    const ds = csv('a,b\n1,x\n1,x\n,\n2,y\n1,z');
    const deduped = applyStep(ds, { kind: 'removeDuplicates' });
    expect(deduped.rowCount).toBe(4);
    const byA = applyStep(ds, { kind: 'removeDuplicates', columnIds: [columnId(ds, 'a')] });
    expect(rawColumn(byA, 'b')).toEqual(['x', '', 'y']);
    expect(applyStep(ds, { kind: 'removeEmptyRows' }).rowCount).toBe(4);
  });

  it('removes and renames columns', () => {
    const ds = people();
    const removed = applyStep(ds, { kind: 'removeColumns', columnIds: [columnId(ds, 'age'), columnId(ds, 'salary')] });
    expect(removed.columns.map(c => c.name)).toEqual(['name', 'dept', 'joined', 'remote']);
    const renamed = applyStep(ds, { kind: 'renameColumn', columnId: columnId(ds, 'dept'), name: 'Department' });
    expect(renamed.columns[1].name).toBe('Department');
    expect(renamed.columns[1].id).toBe(ds.columns[1].id);
    expect(() => applyStep(ds, { kind: 'renameColumn', columnId: columnId(ds, 'dept'), name: 'AGE' })).toThrow(TransformError);
  });

  it('trims, changes case and finds/replaces', () => {
    const ds = csv('t\n"  Hello   World "\nfoo-bar baz');
    const id = columnId(ds, 't');
    expect(rawColumn(applyStep(ds, { kind: 'trim', columnIds: [id] }), 't')).toEqual(['Hello World', 'foo-bar baz']);
    expect(rawColumn(applyStep(ds, { kind: 'changeCase', columnIds: [id], mode: 'title' }), 't')[1]).toBe('Foo-Bar Baz');
    expect(rawColumn(applyStep(ds, { kind: 'changeCase', columnIds: [id], mode: 'upper' }), 't')[1]).toBe('FOO-BAR BAZ');
    const replaced = applyStep(ds, { kind: 'findReplace', columnIds: [id], find: 'O', replace: '0', matchCase: false, wholeCell: false });
    expect(rawColumn(replaced, 't')).toEqual(['  Hell0   W0rld ', 'f00-bar baz']);
    const whole = applyStep(ds, { kind: 'findReplace', columnIds: [id], find: 'FOO-BAR BAZ', replace: 'x', matchCase: false, wholeCell: true });
    expect(rawColumn(whole, 't')[1]).toBe('x');
    // Special regex characters are taken literally.
    const dots = applyStep(csv('t\na.b.c'), { kind: 'findReplace', columnIds: ['c0'], find: '.', replace: '-', matchCase: true, wholeCell: false });
    expect(rawColumn(dots, 't')).toEqual(['a-b-c']);
  });

  it('re-detects types after text edits', () => {
    // European decimals are text until the comma is replaced with a dot.
    const ds = csv('n\n"1,5"\n"2,25"');
    expect(ds.columns[0].type).toBe('text');
    const fixed = applyStep(ds, { kind: 'findReplace', columnIds: ['c0'], find: ',', replace: '.', matchCase: true, wholeCell: false });
    expect(fixed.columns[0].type).toBe('number');
    expect(Array.from(fixed.columns[0].num!)).toEqual([1.5, 2.25]);
  });

  it('changes data types', () => {
    const ds = csv('code\n00123\n00456');
    const typed = applyStep(ds, { kind: 'changeType', columnId: columnId(ds, 'code'), type: 'number' });
    expect(typed.columns[0].type).toBe('number');
    expect(Array.from(typed.columns[0].num!)).toEqual([123, 456]);
  });

  it('splits and combines columns', () => {
    const ds = csv('name,city\nAnn Lee,Oslo\nBob,Rome\nCid Van Dam,');
    const split = applyStep(ds, { kind: 'splitColumn', columnId: columnId(ds, 'name'), delimiter: ' ', maxParts: 2, keepOriginal: false });
    expect(split.columns.map(c => c.name)).toEqual(['name 1', 'name 2', 'city']);
    expect(rawColumn(split, 'name 2')).toEqual(['Lee', '', 'Van Dam']);

    const combined = applyStep(ds, { kind: 'combineColumns', columnIds: [columnId(ds, 'name'), columnId(ds, 'city')], separator: ', ', name: 'Label', keepOriginals: false });
    expect(combined.columns.map(c => c.name)).toEqual(['Label']);
    expect(rawColumn(combined, 'Label')).toEqual(['Ann Lee, Oslo', 'Bob, Rome', 'Cid Van Dam']);
  });

  it('adds calculated columns with typed results', () => {
    const ds = people();
    const out = applyStep(ds, { kind: 'calculatedColumn', name: 'Monthly', expression: 'ROUND(salary / 12, 2)' });
    const monthly = out.columns.find(c => c.name === 'Monthly')!;
    expect(monthly.type).toBe('number');
    expect(monthly.raw[0]).toBe('4166.67');
    expect(monthly.nulls[4]).toBe(1);
    expect(() => applyStep(ds, { kind: 'calculatedColumn', name: 'age', expression: '1' })).toThrow(/already exists/);
  });

  it('replaces empty values', () => {
    const ds = people();
    const out = applyStep(ds, { kind: 'replaceNulls', columnIds: [columnId(ds, 'age')], value: '0' });
    expect(out.columns[2].raw[2]).toBe('0');
    expect(out.columns[2].num![2]).toBe(0);
    expect(out.columns[2].type).toBe('number');
  });

  it('never modifies the original dataset and shares untouched columns', () => {
    const ds = people();
    const snapshot = ds.columns.map(c => [...c.raw]);
    const steps = applySteps(ds, [
      { kind: 'changeCase', columnIds: [columnId(ds, 'name')], mode: 'upper' },
      { kind: 'removeColumns', columnIds: [columnId(ds, 'remote')] },
      { kind: 'renameColumn', columnId: columnId(ds, 'dept'), name: 'Dept' },
    ]);
    expect(steps).toHaveLength(4);
    expect(ds.columns.map(c => [...c.raw])).toEqual(snapshot);
    expect(steps[1].columns[2]).toBe(ds.columns[2]);
    expect(steps[3].columns.map(c => c.name)).toEqual(['name', 'Dept', 'age', 'salary', 'joined']);
    expect(describeStep({ kind: 'renameColumn', columnId: columnId(ds, 'dept'), name: 'Dept' }, ds)).toBe('Rename dept → Dept');
  });
});
