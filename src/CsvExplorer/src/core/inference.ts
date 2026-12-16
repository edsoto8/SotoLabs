import type { Column, DataType, DateOrder } from './types';

/**
 * Data type inference engine: recognises nulls, numbers, dates and booleans in
 * text values and builds typed columns.
 */

const NULL_TOKENS = new Set(['null', 'n/a', '#n/a', 'nan', 'nil', '(null)']);

/** Share of non-null values that must parse for a column to get a non-text type. */
export const TYPE_THRESHOLD = 0.98;

export function isNullToken(value: string): boolean {
  const s = value.trim();
  return s === '' || (s.length <= 6 && NULL_TOKENS.has(s.toLowerCase()));
}

// ---------------------------------------------------------------------------
// Numbers
// ---------------------------------------------------------------------------

const NUMBER_RE =
  /^([+-])?([$€£¥])?([+-])?(\d{1,3}(?:,\d{3})+|\d+)?(?:\.(\d*))?(?:[eE]([+-]?\d+))?\s?(%)?\s?([$€£¥])?$/;

/**
 * Parses numbers such as `42`, `-3.5`, `1,234.56`, `$1,200`, `(45.10)` (accounting
 * negative), `1e6` and `12%` (as 0.12, like spreadsheets do). Returns NaN otherwise.
 */
export function parseNumber(input: string): number {
  let s = input.trim();
  if (s === '') return NaN;

  let negative = false;
  if (s.length > 2 && s[0] === '(' && s[s.length - 1] === ')') {
    negative = true;
    s = s.slice(1, -1).trim();
  }

  const m = NUMBER_RE.exec(s);
  if (!m) return NaN;
  const [, sign1, currency1, sign2, intPart, frac, exp, percent, currency2] = m;
  if (intPart === undefined && (frac === undefined || frac === '')) return NaN;
  if (frac === '' && intPart === undefined) return NaN;
  if (sign1 && sign2) return NaN;
  if (currency1 && currency2) return NaN;
  if (percent && (currency1 || currency2)) return NaN;

  const text = (intPart ?? '0').replace(/,/g, '') + (frac ? `.${frac}` : '') + (exp ? `e${exp}` : '');
  let value = Number(text);
  if (!Number.isFinite(value)) return NaN;
  if (sign1 === '-' || sign2 === '-') value = -value;
  if (negative) value = -value;
  if (percent) value /= 100;
  return value;
}

/**
 * Values like `007` or 16+ digit identifiers look numeric but are really codes;
 * treating them as numbers would lose leading zeros or precision.
 */
function looksLikeIdentifier(s: string): boolean {
  const t = s.trim();
  if (/^[+-]?0\d/.test(t)) return true;
  const digits = /^[+-]?(\d+)$/.exec(t);
  return digits !== null && digits[1].length > 15;
}

// ---------------------------------------------------------------------------
// Booleans
// ---------------------------------------------------------------------------

const TRUE_TOKENS = new Set(['true', 'yes', 'y', 't']);
const FALSE_TOKENS = new Set(['false', 'no', 'n', 'f']);

/** 1 for true, 0 for false, NaN when the value is not a boolean word. */
export function parseBoolean(input: string): number {
  const s = input.trim().toLowerCase();
  if (TRUE_TOKENS.has(s)) return 1;
  if (FALSE_TOKENS.has(s)) return 0;
  return NaN;
}

// ---------------------------------------------------------------------------
// Dates
// ---------------------------------------------------------------------------

const MONTHS: Record<string, number> = {
  jan: 1, january: 1, feb: 2, february: 2, mar: 3, march: 3, apr: 4, april: 4, may: 5,
  jun: 6, june: 6, jul: 7, july: 7, aug: 8, august: 8, sep: 9, sept: 9, september: 9,
  oct: 10, october: 10, nov: 11, november: 11, dec: 12, december: 12,
};

const ISO_RE =
  /^(\d{4})-(\d{1,2})-(\d{1,2})(?:[T ](\d{1,2}):(\d{2})(?::(\d{2})(?:\.(\d{1,9}))?)?\s*(Z|[+-]\d{2}:?\d{2})?)?$/i;
const NUMERIC_RE =
  /^(\d{1,4})[/.-](\d{1,2})[/.-](\d{1,4})(?:[ T](\d{1,2}):(\d{2})(?::(\d{2}))?\s*([ap]m)?)?$/i;
const DAY_MONTH_NAME_RE =
  /^(\d{1,2})(?:st|nd|rd|th)?[ -]([a-z]{3,9})\.?,?[ -](\d{2,4})(?:,?\s+(\d{1,2}):(\d{2})(?::(\d{2}))?\s*([ap]m)?)?$/i;
const MONTH_NAME_DAY_RE =
  /^([a-z]{3,9})\.?[ -](\d{1,2})(?:st|nd|rd|th)?,?[ -](\d{4})(?:,?\s+(\d{1,2}):(\d{2})(?::(\d{2}))?\s*([ap]m)?)?$/i;
const WEEKDAY_PREFIX_RE = /^(?:mon|tue|tues|wed|thu|thur|thurs|fri|sat|sun)[a-z]*\.?,?\s+/i;

function daysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

function expandYear(y: number, digits: number): number {
  if (digits > 2) return y;
  return y < 50 ? 2000 + y : 1900 + y;
}

function to24h(hour: number, meridiem: string | undefined): number {
  if (!meridiem) return hour;
  const pm = meridiem.toLowerCase() === 'pm';
  if (hour === 12) return pm ? 12 : 0;
  return pm ? hour + 12 : hour;
}

function build(
  year: number, month: number, day: number,
  hour = 0, minute = 0, second = 0, ms = 0,
): number {
  if (year < 1000 || year > 9999 || month < 1 || month > 12) return NaN;
  if (day < 1 || day > daysInMonth(year, month)) return NaN;
  if (hour > 23 || minute > 59 || second > 59) return NaN;
  return Date.UTC(year, month - 1, day, hour, minute, second, ms);
}

/**
 * Parses a date (optionally with time) to epoch milliseconds in UTC. `order`
 * resolves ambiguous numeric dates such as 03/04/2024; ISO dates and dates with
 * month names are unambiguous. Returns NaN when the text is not a date.
 */
export function parseDate(input: string, order: DateOrder = 'MDY'): number {
  let s = input.trim();
  if (s.length < 6 || s.length > 40) return NaN;
  s = s.replace(WEEKDAY_PREFIX_RE, '');

  let m = ISO_RE.exec(s);
  if (m) {
    const ms = m[7] ? Number(m[7].slice(0, 3).padEnd(3, '0')) : 0;
    let t = build(+m[1], +m[2], +m[3], m[4] ? +m[4] : 0, m[5] ? +m[5] : 0, m[6] ? +m[6] : 0, ms);
    const zone = m[8];
    if (!Number.isNaN(t) && zone && zone.toUpperCase() !== 'Z') {
      const sign = zone[0] === '-' ? -1 : 1;
      const digits = zone.slice(1).replace(':', '');
      t -= sign * (Number(digits.slice(0, 2)) * 60 + Number(digits.slice(2, 4))) * 60_000;
    }
    return t;
  }

  m = NUMERIC_RE.exec(s);
  if (m) {
    const [, a, b, c, hh, mm, ss, meridiem] = m;
    const hour = hh ? to24h(+hh, meridiem) : 0;
    const minute = mm ? +mm : 0;
    const second = ss ? +ss : 0;
    if (hh && meridiem && (+hh < 1 || +hh > 12)) return NaN;
    if (a.length === 4) return build(+a, +b, +c, hour, minute, second);
    if (c.length !== 2 && c.length !== 4) return NaN;
    const year = expandYear(+c, c.length);
    return order === 'DMY'
      ? build(year, +b, +a, hour, minute, second)
      : build(year, +a, +b, hour, minute, second);
  }

  m = DAY_MONTH_NAME_RE.exec(s);
  if (m) {
    const month = MONTHS[m[2].toLowerCase()];
    if (!month) return NaN;
    const hour = m[4] ? to24h(+m[4], m[7]) : 0;
    return build(expandYear(+m[3], m[3].length), month, +m[1], hour, m[5] ? +m[5] : 0, m[6] ? +m[6] : 0);
  }

  m = MONTH_NAME_DAY_RE.exec(s);
  if (m) {
    const month = MONTHS[m[1].toLowerCase()];
    if (!month) return NaN;
    const hour = m[4] ? to24h(+m[4], m[7]) : 0;
    return build(+m[3], month, +m[2], hour, m[5] ? +m[5] : 0, m[6] ? +m[6] : 0);
  }

  return NaN;
}

/** Looks at numeric dates (a/b/yyyy) to decide whether they are month-first or day-first. */
export function detectDateOrder(values: Iterable<string>): DateOrder {
  let dayFirst = 0;
  let monthFirst = 0;
  for (const value of values) {
    const m = NUMERIC_RE.exec(value.trim());
    if (!m || m[1].length === 4) continue;
    const a = +m[1];
    const b = +m[2];
    if (a > 12 && b <= 12) dayFirst++;
    else if (b > 12 && a <= 12) monthFirst++;
  }
  return dayFirst > monthFirst ? 'DMY' : 'MDY';
}

// ---------------------------------------------------------------------------
// Column construction
// ---------------------------------------------------------------------------

export function computeNulls(raw: readonly string[]): Uint8Array {
  const nulls = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) {
    if (isNullToken(raw[i])) nulls[i] = 1;
  }
  return nulls;
}

/** Detects the most specific type that fits (almost) all non-null values. */
export function inferType(raw: readonly string[], nulls: Uint8Array): { type: DataType; dateOrder?: DateOrder } {
  // Large columns are inferred from an evenly spaced sample; the full column is
  // parsed afterwards and anything that does not fit is reported as invalid.
  const maxSample = 20_000;
  const step = raw.length > maxSample ? raw.length / maxSample : 1;

  const sample: string[] = [];
  for (let p = 0; p < raw.length; p += step) {
    const i = Math.floor(p);
    if (!nulls[i]) sample.push(raw[i]);
  }
  if (sample.length === 0) return { type: 'text' };

  let numbers = 0;
  let booleans = 0;
  let identifiers = 0;
  for (const value of sample) {
    if (!Number.isNaN(parseBoolean(value))) booleans++;
    if (!Number.isNaN(parseNumber(value))) {
      numbers++;
      if (looksLikeIdentifier(value)) identifiers++;
    }
  }

  const needed = Math.ceil(sample.length * TYPE_THRESHOLD);
  if (booleans === sample.length) return { type: 'boolean' };
  if (numbers >= needed && identifiers === 0) return { type: 'number' };
  if (numbers >= needed) return { type: 'text' };

  const dateOrder = detectDateOrder(sample);
  let dates = 0;
  for (const value of sample) {
    if (!Number.isNaN(parseDate(value, dateOrder))) dates++;
  }
  if (dates >= needed) return { type: 'date', dateOrder };

  return { type: 'text' };
}

export function parseTyped(raw: readonly string[], nulls: Uint8Array, type: DataType, dateOrder: DateOrder = 'MDY') {
  if (type === 'text') return { num: null, invalid: 0 };
  const num = new Float64Array(raw.length);
  let invalid = 0;
  const parse =
    type === 'number' ? parseNumber : type === 'boolean' ? parseBoolean : (s: string) => parseDate(s, dateOrder);
  for (let i = 0; i < raw.length; i++) {
    if (nulls[i]) {
      num[i] = NaN;
      continue;
    }
    const v = parse(raw[i]);
    num[i] = v;
    if (Number.isNaN(v)) invalid++;
  }
  return { num, invalid };
}

export interface BuildColumnOptions {
  /** Force a type instead of detecting one. */
  type?: DataType;
  /** Keep this as the detected type (used when re-typing an existing column). */
  detectedType?: DataType;
  dateOrder?: DateOrder;
  nulls?: Uint8Array;
}

export function buildColumn(id: string, name: string, raw: readonly string[], options: BuildColumnOptions = {}): Column {
  const nulls = options.nulls ?? computeNulls(raw);
  const detected = options.detectedType
    ? { type: options.detectedType, dateOrder: options.dateOrder }
    : inferType(raw, nulls);
  const type = options.type ?? detected.type;
  const dateOrder =
    type === 'date' ? options.dateOrder ?? detected.dateOrder ?? detectDateOrder(sampleValues(raw, nulls)) : undefined;
  const { num, invalid } = parseTyped(raw, nulls, type, dateOrder);
  return { id, name, type, detectedType: detected.type, raw, nulls, num, invalid, dateOrder };
}

function* sampleValues(raw: readonly string[], nulls: Uint8Array, limit = 5000): Iterable<string> {
  let n = 0;
  for (let i = 0; i < raw.length && n < limit; i++) {
    if (!nulls[i]) {
      n++;
      yield raw[i];
    }
  }
}

/** Re-types a column (user override), keeping its raw text. */
export function retypeColumn(column: Column, type: DataType): Column {
  if (type === column.type) return column;
  return buildColumn(column.id, column.name, column.raw, {
    type,
    detectedType: column.detectedType,
    nulls: column.nulls,
    dateOrder: type === 'date' ? column.dateOrder : undefined,
  });
}
