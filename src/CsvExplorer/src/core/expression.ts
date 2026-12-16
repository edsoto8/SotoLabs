import { cellValue } from './dataset';
import { parseDate, parseNumber } from './inference';
import { formatDate, formatNumber } from './format';
import type { CellValue, Column, Dataset } from './types';

/**
 * Safe expression language for calculated columns.
 *
 * Expressions are tokenised and parsed into an AST, then compiled into plain
 * closures. Nothing is ever passed to eval/Function, there is no property
 * access, and functions come from a fixed allow-list, so an expression can only
 * compute a value from the row it is given.
 *
 *   [Unit Price] * Quantity
 *   IF(Amount > 1000, "Large", "Small")
 *   UPPER(LEFT(Region, 3)) & "-" & YEAR(OrderDate)
 */

export class ExpressionError extends Error {
  constructor(message: string, readonly position?: number) {
    super(message);
    this.name = 'ExpressionError';
  }
}

export const MAX_EXPRESSION_LENGTH = 2000;
const MAX_DEPTH = 100;

// ---------------------------------------------------------------------------
// Tokenizer
// ---------------------------------------------------------------------------

type TokenType = 'number' | 'string' | 'ident' | 'column' | 'op' | 'lparen' | 'rparen' | 'comma' | 'eof';

interface Token {
  type: TokenType;
  value: string;
  pos: number;
}

const OPERATORS = ['<=', '>=', '<>', '!=', '==', '&&', '||', '+', '-', '*', '/', '%', '^', '&', '=', '<', '>', '!'];

export function tokenize(source: string): Token[] {
  if (source.length > MAX_EXPRESSION_LENGTH) {
    throw new ExpressionError(`Expressions are limited to ${MAX_EXPRESSION_LENGTH} characters.`);
  }
  const tokens: Token[] = [];
  let i = 0;
  while (i < source.length) {
    const ch = source[i];
    if (/\s/.test(ch)) {
      i++;
      continue;
    }
    const start = i;

    if (/[0-9]/.test(ch) || (ch === '.' && /[0-9]/.test(source[i + 1] ?? ''))) {
      const m = /^(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?/.exec(source.slice(i))!;
      tokens.push({ type: 'number', value: m[0], pos: start });
      i += m[0].length;
      continue;
    }

    if (ch === '"' || ch === "'") {
      let value = '';
      i++;
      for (;;) {
        if (i >= source.length) throw new ExpressionError('Unterminated text value: add a closing quote.', start);
        const c = source[i];
        if (c === ch) {
          if (source[i + 1] === ch) {
            value += ch;
            i += 2;
            continue;
          }
          i++;
          break;
        }
        if (c === '\\' && i + 1 < source.length) {
          const next = source[i + 1];
          value += next === 'n' ? '\n' : next === 't' ? '\t' : next;
          i += 2;
          continue;
        }
        value += c;
        i++;
      }
      tokens.push({ type: 'string', value, pos: start });
      continue;
    }

    if (ch === '[') {
      const end = source.indexOf(']', i + 1);
      if (end < 0) throw new ExpressionError('Missing "]" after column name.', start);
      tokens.push({ type: 'column', value: source.slice(i + 1, end), pos: start });
      i = end + 1;
      continue;
    }

    if (/[A-Za-z_À-￿]/.test(ch)) {
      const m = /^[A-Za-z_À-￿][A-Za-z0-9_À-￿]*/.exec(source.slice(i))!;
      tokens.push({ type: 'ident', value: m[0], pos: start });
      i += m[0].length;
      continue;
    }

    if (ch === '(') tokens.push({ type: 'lparen', value: ch, pos: start });
    else if (ch === ')') tokens.push({ type: 'rparen', value: ch, pos: start });
    else if (ch === ',') tokens.push({ type: 'comma', value: ch, pos: start });
    else {
      const op = OPERATORS.find(o => source.startsWith(o, i));
      if (!op) throw new ExpressionError(`Unexpected character "${ch}".`, start);
      tokens.push({ type: 'op', value: op, pos: start });
      i += op.length;
      continue;
    }
    i++;
  }
  tokens.push({ type: 'eof', value: '', pos: source.length });
  return tokens;
}

// ---------------------------------------------------------------------------
// Parser
// ---------------------------------------------------------------------------

export type Node =
  | { kind: 'literal'; value: CellValue }
  | { kind: 'column'; name: string; pos: number }
  | { kind: 'unary'; op: string; operand: Node }
  | { kind: 'binary'; op: string; left: Node; right: Node }
  | { kind: 'call'; name: string; args: Node[]; pos: number };

export function parseExpression(source: string): Node {
  const tokens = tokenize(source);
  let p = 0;
  let depth = 0;

  const peek = () => tokens[p];
  const next = () => tokens[p++];
  const isKeyword = (t: Token, word: string) => t.type === 'ident' && t.value.toUpperCase() === word;
  const isOp = (t: Token, ...ops: string[]) => t.type === 'op' && ops.includes(t.value);

  const enter = () => {
    if (++depth > MAX_DEPTH) throw new ExpressionError('Expression is nested too deeply.');
  };

  function or(): Node {
    let left = and();
    while (isKeyword(peek(), 'OR') || isOp(peek(), '||')) {
      next();
      left = { kind: 'binary', op: 'or', left, right: and() };
    }
    return left;
  }

  function and(): Node {
    let left = not();
    while (isKeyword(peek(), 'AND') || isOp(peek(), '&&')) {
      next();
      left = { kind: 'binary', op: 'and', left, right: not() };
    }
    return left;
  }

  function not(): Node {
    if (isKeyword(peek(), 'NOT') && tokens[p + 1]?.type !== 'lparen') {
      next();
      enter();
      const operand = not();
      depth--;
      return { kind: 'unary', op: 'not', operand };
    }
    if (isOp(peek(), '!')) {
      next();
      enter();
      const operand = not();
      depth--;
      return { kind: 'unary', op: 'not', operand };
    }
    return comparison();
  }

  function comparison(): Node {
    const left = concat();
    const t = peek();
    if (isOp(t, '=', '==', '!=', '<>', '<', '<=', '>', '>=')) {
      next();
      const op = t.value === '==' ? '=' : t.value === '<>' ? '!=' : t.value;
      return { kind: 'binary', op, left, right: concat() };
    }
    return left;
  }

  function concat(): Node {
    let left = additive();
    while (isOp(peek(), '&')) {
      next();
      left = { kind: 'binary', op: '&', left, right: additive() };
    }
    return left;
  }

  function additive(): Node {
    let left = multiplicative();
    while (isOp(peek(), '+', '-')) {
      const op = next().value;
      left = { kind: 'binary', op, left, right: multiplicative() };
    }
    return left;
  }

  function multiplicative(): Node {
    let left = unary();
    while (isOp(peek(), '*', '/', '%')) {
      const op = next().value;
      left = { kind: 'binary', op, left, right: unary() };
    }
    return left;
  }

  function unary(): Node {
    if (isOp(peek(), '-', '+')) {
      const op = next().value;
      enter();
      const operand = unary();
      depth--;
      return op === '-' ? { kind: 'unary', op: 'neg', operand } : operand;
    }
    return power();
  }

  function power(): Node {
    const base = primary();
    if (isOp(peek(), '^')) {
      next();
      enter();
      const exponent = unary();
      depth--;
      return { kind: 'binary', op: '^', left: base, right: exponent };
    }
    return base;
  }

  function primary(): Node {
    const t = next();
    switch (t.type) {
      case 'number':
        return { kind: 'literal', value: Number(t.value) };
      case 'string':
        return { kind: 'literal', value: t.value };
      case 'column':
        return { kind: 'column', name: t.value.trim(), pos: t.pos };
      case 'lparen': {
        enter();
        const inner = or();
        depth--;
        if (next().type !== 'rparen') throw new ExpressionError('Missing ")".', t.pos);
        return inner;
      }
      case 'ident': {
        const upper = t.value.toUpperCase();
        if (peek().type === 'lparen') {
          next();
          enter();
          const args: Node[] = [];
          if (peek().type !== 'rparen') {
            args.push(or());
            while (peek().type === 'comma') {
              next();
              args.push(or());
            }
          }
          depth--;
          if (next().type !== 'rparen') throw new ExpressionError(`Missing ")" after the arguments of ${upper}.`, t.pos);
          return { kind: 'call', name: upper, args, pos: t.pos };
        }
        if (upper === 'TRUE') return { kind: 'literal', value: true };
        if (upper === 'FALSE') return { kind: 'literal', value: false };
        if (upper === 'NULL') return { kind: 'literal', value: null };
        return { kind: 'column', name: t.value, pos: t.pos };
      }
      case 'eof':
        throw new ExpressionError('The expression ended unexpectedly.', t.pos);
      default:
        throw new ExpressionError(`Unexpected "${t.value}".`, t.pos);
    }
  }

  const tree = or();
  if (peek().type !== 'eof') {
    const t = peek();
    throw new ExpressionError(`Unexpected "${t.value}" — is an operator or comma missing?`, t.pos);
  }
  return tree;
}

// ---------------------------------------------------------------------------
// Value helpers
// ---------------------------------------------------------------------------

function toNumber(v: CellValue): number | null {
  if (v === null) return null;
  if (typeof v === 'number') return Number.isFinite(v) ? v : null;
  if (typeof v === 'boolean') return v ? 1 : 0;
  if (v instanceof Date) return v.getTime();
  const n = parseNumber(v);
  return Number.isNaN(n) ? null : n;
}

function toText(v: CellValue): string {
  if (v === null) return '';
  if (typeof v === 'number') return formatNumber(v);
  if (typeof v === 'boolean') return v ? 'true' : 'false';
  if (v instanceof Date) return formatDate(v.getTime());
  return v;
}

function toDate(v: CellValue): Date | null {
  if (v === null) return null;
  if (v instanceof Date) return v;
  if (typeof v === 'string') {
    const ms = parseDate(v, 'YMD');
    const t = Number.isNaN(ms) ? parseDate(v, 'MDY') : ms;
    return Number.isNaN(t) ? null : new Date(t);
  }
  return null;
}

function truthy(v: CellValue): boolean {
  if (v === null) return false;
  if (typeof v === 'boolean') return v;
  if (typeof v === 'number') return v !== 0 && !Number.isNaN(v);
  if (v instanceof Date) return true;
  const s = v.trim().toLowerCase();
  return s !== '' && s !== 'false' && s !== '0' && s !== 'no';
}

const DAY = 86_400_000;

function compare(a: CellValue, b: CellValue): number | null {
  if (a === null || b === null) return null;
  if (a instanceof Date || b instanceof Date) {
    const x = toDate(a);
    const y = toDate(b);
    return x && y ? Math.sign(x.getTime() - y.getTime()) : null;
  }
  const x = toNumber(a);
  const y = toNumber(b);
  if (x !== null && y !== null && (typeof a !== 'string' || typeof b !== 'string')) return Math.sign(x - y);
  if (typeof a === 'string' && typeof b === 'string' && x !== null && y !== null) return Math.sign(x - y);
  return toText(a).localeCompare(toText(b), 'en', { sensitivity: 'base' });
}

function arithmetic(op: string, a: CellValue, b: CellValue): CellValue {
  if (a === null || b === null) return null;

  // Date arithmetic: date ± days, date − date = days.
  if (a instanceof Date || b instanceof Date) {
    if (op === '-' && a instanceof Date && b instanceof Date) return (a.getTime() - b.getTime()) / DAY;
    if ((op === '+' || op === '-') && a instanceof Date) {
      const days = toNumber(b);
      return days === null ? null : new Date(a.getTime() + (op === '+' ? days : -days) * DAY);
    }
    if (op === '+' && b instanceof Date) {
      const days = toNumber(a);
      return days === null ? null : new Date(b.getTime() + days * DAY);
    }
    return null;
  }

  const x = toNumber(a);
  const y = toNumber(b);
  if (x === null || y === null) {
    // "+" between text values joins them, which is what people usually mean.
    return op === '+' ? toText(a) + toText(b) : null;
  }
  switch (op) {
    case '+':
      return x + y;
    case '-':
      return x - y;
    case '*':
      return x * y;
    case '/':
      return y === 0 ? null : x / y;
    case '%':
      return y === 0 ? null : x % y;
    case '^': {
      const r = Math.pow(x, y);
      return Number.isFinite(r) ? r : null;
    }
    default:
      return null;
  }
}

// ---------------------------------------------------------------------------
// Functions
// ---------------------------------------------------------------------------

type Evaluator = (row: number) => CellValue;

interface FunctionDef {
  min: number;
  max: number;
  signature: string;
  description: string;
  /** Receives lazily evaluated arguments, so IF/COALESCE only evaluate what they need. */
  impl: (args: Evaluator[], row: number) => CellValue;
}

const num1 = (f: (x: number) => number) => (args: Evaluator[], row: number) => {
  const x = toNumber(args[0](row));
  if (x === null) return null;
  const r = f(x);
  return Number.isFinite(r) ? r : null;
};

const text1 = (f: (s: string) => CellValue) => (args: Evaluator[], row: number) => {
  const v = args[0](row);
  return v === null ? null : f(toText(v));
};

const date1 = (f: (d: Date) => number) => (args: Evaluator[], row: number) => {
  const d = toDate(args[0](row));
  return d ? f(d) : null;
};

export const FUNCTIONS: ReadonlyMap<string, FunctionDef> = new Map<string, FunctionDef>([
  ['IF', { min: 2, max: 3, signature: 'IF(condition, then, else)', description: 'Chooses a value by condition.',
    impl: (a, r) => (truthy(a[0](r)) ? a[1](r) : a[2] ? a[2](r) : null) }],
  ['AND', { min: 1, max: 50, signature: 'AND(a, b, …)', description: 'True when all arguments are true.',
    impl: (a, r) => a.every(f => truthy(f(r))) }],
  ['OR', { min: 1, max: 50, signature: 'OR(a, b, …)', description: 'True when any argument is true.',
    impl: (a, r) => a.some(f => truthy(f(r))) }],
  ['NOT', { min: 1, max: 1, signature: 'NOT(value)', description: 'Negates a condition.',
    impl: (a, r) => !truthy(a[0](r)) }],
  ['ROUND', { min: 1, max: 2, signature: 'ROUND(number, digits)', description: 'Rounds to the given decimals.',
    impl: (a, r) => {
      const x = toNumber(a[0](r));
      const d = a[1] ? toNumber(a[1](r)) ?? 0 : 0;
      if (x === null) return null;
      const f = Math.pow(10, Math.max(-15, Math.min(15, Math.trunc(d))));
      return Math.round((x + Number.EPSILON * Math.sign(x)) * f) / f;
    } }],
  ['FLOOR', { min: 1, max: 1, signature: 'FLOOR(number)', description: 'Rounds down.', impl: num1(Math.floor) }],
  ['CEIL', { min: 1, max: 1, signature: 'CEIL(number)', description: 'Rounds up.', impl: num1(Math.ceil) }],
  ['ABS', { min: 1, max: 1, signature: 'ABS(number)', description: 'Absolute value.', impl: num1(Math.abs) }],
  ['SQRT', { min: 1, max: 1, signature: 'SQRT(number)', description: 'Square root.', impl: num1(Math.sqrt) }],
  ['LN', { min: 1, max: 1, signature: 'LN(number)', description: 'Natural logarithm.', impl: num1(Math.log) }],
  ['LOG10', { min: 1, max: 1, signature: 'LOG10(number)', description: 'Base-10 logarithm.', impl: num1(Math.log10) }],
  ['POWER', { min: 2, max: 2, signature: 'POWER(number, exponent)', description: 'Raises to a power.',
    impl: (a, r) => arithmetic('^', a[0](r), a[1](r)) }],
  ['MOD', { min: 2, max: 2, signature: 'MOD(number, divisor)', description: 'Remainder of a division.',
    impl: (a, r) => arithmetic('%', a[0](r), a[1](r)) }],
  ['MIN', { min: 1, max: 50, signature: 'MIN(a, b, …)', description: 'Smallest number.',
    impl: (a, r) => {
      const xs = a.map(f => toNumber(f(r))).filter((x): x is number => x !== null);
      return xs.length ? Math.min(...xs) : null;
    } }],
  ['MAX', { min: 1, max: 50, signature: 'MAX(a, b, …)', description: 'Largest number.',
    impl: (a, r) => {
      const xs = a.map(f => toNumber(f(r))).filter((x): x is number => x !== null);
      return xs.length ? Math.max(...xs) : null;
    } }],
  ['LEN', { min: 1, max: 1, signature: 'LEN(text)', description: 'Number of characters.', impl: text1(s => s.length) }],
  ['UPPER', { min: 1, max: 1, signature: 'UPPER(text)', description: 'Upper case.', impl: text1(s => s.toUpperCase()) }],
  ['LOWER', { min: 1, max: 1, signature: 'LOWER(text)', description: 'Lower case.', impl: text1(s => s.toLowerCase()) }],
  ['TRIM', { min: 1, max: 1, signature: 'TRIM(text)', description: 'Removes surrounding spaces.', impl: text1(s => s.trim()) }],
  ['LEFT', { min: 2, max: 2, signature: 'LEFT(text, count)', description: 'First characters.',
    impl: (a, r) => {
      const v = a[0](r);
      const n = toNumber(a[1](r));
      return v === null || n === null ? null : toText(v).slice(0, Math.max(0, n));
    } }],
  ['RIGHT', { min: 2, max: 2, signature: 'RIGHT(text, count)', description: 'Last characters.',
    impl: (a, r) => {
      const v = a[0](r);
      const n = toNumber(a[1](r));
      if (v === null || n === null) return null;
      const s = toText(v);
      return n <= 0 ? '' : s.slice(-n);
    } }],
  ['MID', { min: 2, max: 3, signature: 'MID(text, start, length)', description: 'Characters from a 1-based position.',
    impl: (a, r) => {
      const v = a[0](r);
      const start = toNumber(a[1](r));
      const len = a[2] ? toNumber(a[2](r)) : null;
      if (v === null || start === null) return null;
      const s = toText(v);
      const from = Math.max(0, start - 1);
      return len === null ? s.slice(from) : s.slice(from, from + Math.max(0, len));
    } }],
  ['REPLACE', { min: 3, max: 3, signature: 'REPLACE(text, find, replacement)', description: 'Replaces every occurrence.',
    impl: (a, r) => {
      const v = a[0](r);
      if (v === null) return null;
      const find = toText(a[1](r));
      return find === '' ? toText(v) : toText(v).split(find).join(toText(a[2](r)));
    } }],
  ['CONTAINS', { min: 2, max: 2, signature: 'CONTAINS(text, search)', description: 'True if text contains search (any case).',
    impl: (a, r) => toText(a[0](r)).toLowerCase().includes(toText(a[1](r)).toLowerCase()) }],
  ['STARTSWITH', { min: 2, max: 2, signature: 'STARTSWITH(text, prefix)', description: 'True if text starts with prefix.',
    impl: (a, r) => toText(a[0](r)).toLowerCase().startsWith(toText(a[1](r)).toLowerCase()) }],
  ['ENDSWITH', { min: 2, max: 2, signature: 'ENDSWITH(text, suffix)', description: 'True if text ends with suffix.',
    impl: (a, r) => toText(a[0](r)).toLowerCase().endsWith(toText(a[1](r)).toLowerCase()) }],
  ['CONCAT', { min: 1, max: 50, signature: 'CONCAT(a, b, …)', description: 'Joins values as text.',
    impl: (a, r) => a.map(f => toText(f(r))).join('') }],
  ['TEXT', { min: 1, max: 1, signature: 'TEXT(value)', description: 'Converts to text.',
    impl: (a, r) => { const v = a[0](r); return v === null ? null : toText(v); } }],
  ['NUMBER', { min: 1, max: 1, signature: 'NUMBER(value)', description: 'Converts to a number.',
    impl: (a, r) => toNumber(a[0](r)) }],
  ['COALESCE', { min: 1, max: 50, signature: 'COALESCE(a, b, …)', description: 'First non-empty value.',
    impl: (a, r) => {
      for (const f of a) {
        const v = f(r);
        if (v !== null && v !== '') return v;
      }
      return null;
    } }],
  ['ISNULL', { min: 1, max: 1, signature: 'ISNULL(value)', description: 'True if the value is empty.',
    impl: (a, r) => { const v = a[0](r); return v === null || v === ''; } }],
  ['YEAR', { min: 1, max: 1, signature: 'YEAR(date)', description: 'Year of a date.', impl: date1(d => d.getUTCFullYear()) }],
  ['MONTH', { min: 1, max: 1, signature: 'MONTH(date)', description: 'Month (1–12).', impl: date1(d => d.getUTCMonth() + 1) }],
  ['DAY', { min: 1, max: 1, signature: 'DAY(date)', description: 'Day of the month.', impl: date1(d => d.getUTCDate()) }],
  ['WEEKDAY', { min: 1, max: 1, signature: 'WEEKDAY(date)', description: 'Day of week, 1 = Sunday … 7 = Saturday.',
    impl: date1(d => d.getUTCDay() + 1) }],
  ['DATE', { min: 3, max: 3, signature: 'DATE(year, month, day)', description: 'Builds a date.',
    impl: (a, r) => {
      const [y, m, d] = a.map(f => toNumber(f(r)));
      if (y === null || m === null || d === null) return null;
      const t = Date.UTC(y, m - 1, d);
      return Number.isNaN(t) ? null : new Date(t);
    } }],
  ['DATEDIFF', { min: 2, max: 2, signature: 'DATEDIFF(end, start)', description: 'Days between two dates.',
    impl: (a, r) => {
      const x = toDate(a[0](r));
      const y = toDate(a[1](r));
      return x && y ? Math.round((x.getTime() - y.getTime()) / DAY) : null;
    } }],
]);

// ---------------------------------------------------------------------------
// Compiler
// ---------------------------------------------------------------------------

function editDistance(a: string, b: string): number {
  const dp = Array.from({ length: b.length + 1 }, (_, j) => j);
  for (let i = 1; i <= a.length; i++) {
    let prev = dp[0];
    dp[0] = i;
    for (let j = 1; j <= b.length; j++) {
      const tmp = dp[j];
      dp[j] = Math.min(dp[j] + 1, dp[j - 1] + 1, prev + (a[i - 1] === b[j - 1] ? 0 : 1));
      prev = tmp;
    }
  }
  return dp[b.length];
}

function suggest(name: string, candidates: string[]): string | undefined {
  let best: string | undefined;
  let bestDistance = Infinity;
  for (const c of candidates) {
    const d = editDistance(name.toLowerCase(), c.toLowerCase());
    if (d < bestDistance) {
      bestDistance = d;
      best = c;
    }
  }
  return bestDistance <= Math.max(2, Math.floor(name.length / 3)) ? best : undefined;
}

export interface CompiledExpression {
  evaluate: Evaluator;
  /** Ids of the columns the expression reads. */
  columnIds: string[];
}

export function compileExpression(source: string, dataset: Dataset): CompiledExpression {
  if (source.trim() === '') throw new ExpressionError('Enter an expression.');
  const tree = parseExpression(source);
  const columnIds = new Set<string>();

  const resolveColumn = (name: string, pos: number): Column => {
    const lower = name.toLowerCase();
    const column = dataset.columns.find(c => c.name.toLowerCase() === lower);
    if (!column) {
      const fn = FUNCTIONS.has(name.toUpperCase()) ? ` (${name.toUpperCase()} is a function: add parentheses)` : '';
      const hint = suggest(name, dataset.columns.map(c => c.name));
      throw new ExpressionError(
        `Unknown column "${name}"${fn}.${hint ? ` Did you mean [${hint}]?` : ' Put names with spaces in [brackets].'}`,
        pos,
      );
    }
    columnIds.add(column.id);
    return column;
  };

  const compile = (node: Node): Evaluator => {
    switch (node.kind) {
      case 'literal': {
        const value = node.value;
        return () => value;
      }
      case 'column': {
        const column = resolveColumn(node.name, node.pos);
        return row => cellValue(column, row);
      }
      case 'unary': {
        const operand = compile(node.operand);
        if (node.op === 'not') return row => !truthy(operand(row));
        return row => {
          const x = toNumber(operand(row));
          return x === null ? null : -x;
        };
      }
      case 'binary': {
        const left = compile(node.left);
        const right = compile(node.right);
        switch (node.op) {
          case 'and':
            return row => truthy(left(row)) && truthy(right(row));
          case 'or':
            return row => truthy(left(row)) || truthy(right(row));
          case '&':
            return row => toText(left(row)) + toText(right(row));
          case '=':
          case '!=': {
            const negate = node.op === '!=';
            return row => {
              const a = left(row);
              const b = right(row);
              const equal = a === null || b === null ? a === b : compare(a, b) === 0;
              return negate ? !equal : equal;
            };
          }
          case '<':
          case '<=':
          case '>':
          case '>=': {
            const op = node.op;
            return row => {
              const c = compare(left(row), right(row));
              if (c === null) return false;
              return op === '<' ? c < 0 : op === '<=' ? c <= 0 : op === '>' ? c > 0 : c >= 0;
            };
          }
          default: {
            const op = node.op;
            return row => arithmetic(op, left(row), right(row));
          }
        }
      }
      case 'call': {
        const def = FUNCTIONS.get(node.name);
        if (!def) {
          const hint = suggest(node.name, [...FUNCTIONS.keys()]);
          throw new ExpressionError(`Unknown function ${node.name}.${hint ? ` Did you mean ${hint}?` : ''}`, node.pos);
        }
        if (node.args.length < def.min || node.args.length > def.max) {
          throw new ExpressionError(`${node.name} expects ${def.signature}.`, node.pos);
        }
        const args = node.args.map(compile);
        return row => def.impl(args, row);
      }
    }
  };

  return { evaluate: compile(tree), columnIds: [...columnIds] };
}

export interface EvaluationResult {
  values: CellValue[];
  /** Rows where evaluation failed (their value is empty). */
  errors: number;
  firstError?: string;
}

export function evaluateExpression(source: string, dataset: Dataset): EvaluationResult {
  const { evaluate } = compileExpression(source, dataset);
  const values = new Array<CellValue>(dataset.rowCount);
  let errors = 0;
  let firstError: string | undefined;
  for (let r = 0; r < dataset.rowCount; r++) {
    try {
      const v = evaluate(r);
      values[r] = typeof v === 'number' && !Number.isFinite(v) ? null : v;
    } catch (e) {
      values[r] = null;
      errors++;
      firstError ??= e instanceof Error ? e.message : String(e);
    }
  }
  return { values, errors, firstError };
}
