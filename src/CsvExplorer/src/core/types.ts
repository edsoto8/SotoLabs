/** Logical data type of a column. */
export type DataType = 'number' | 'date' | 'boolean' | 'text';

export const DATA_TYPES: readonly DataType[] = ['text', 'number', 'date', 'boolean'];

/**
 * A column of a dataset, stored column-wise so large datasets do not need one
 * object per row.
 *
 * - `raw` keeps the original text exactly as imported (used for display and export).
 * - `nulls[i] === 1` marks an empty / null cell.
 * - `num` holds the typed value for non-text columns: the number, the date as epoch
 *   milliseconds (UTC), or 1/0 for booleans. It is NaN for nulls and for values
 *   that could not be parsed as the column's type.
 */
export interface Column {
  /** Stable identifier; survives renames so filters, sorts and steps keep working. */
  readonly id: string;
  readonly name: string;
  readonly type: DataType;
  /** Type chosen by automatic detection (before any user override). */
  readonly detectedType: DataType;
  readonly raw: readonly string[];
  readonly nulls: Uint8Array;
  readonly num: Float64Array | null;
  /** Number of non-null values that could not be parsed as `type`. */
  readonly invalid: number;
  /** For dates: how the source text was interpreted (e.g. "MDY"). */
  readonly dateOrder?: DateOrder;
}

export type DateOrder = 'YMD' | 'MDY' | 'DMY';

export interface Dataset {
  readonly name: string;
  readonly columns: readonly Column[];
  readonly rowCount: number;
}

export type SortDirection = 'asc' | 'desc';

export interface SortSpec {
  readonly columnId: string;
  readonly direction: SortDirection;
}

/** A cell value as used by expressions, aggregations and JSON export. */
export type CellValue = string | number | boolean | Date | null;
