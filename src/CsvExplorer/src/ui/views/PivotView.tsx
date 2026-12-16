import { useMemo } from 'preact/hooks';
import { AGGREGATE_FNS, AGGREGATE_LABELS, aggregateApplies, type AggregateFn } from '../../core/aggregate';
import { valueToText } from '../../core/dataset';
import { formatCount, formatDuration, formatStat } from '../../core/format';
import { pivot, pivotToDataset, type PivotResult } from '../../core/pivot';
import type { CellValue } from '../../core/types';
import { store } from '../../state/app';
import { createStore, useSelector } from '../../state/store';
import { ExportButton } from '../components/ExportButton';
import { Icon } from '../components/Icon';
import { ColumnPicker, ScopeToggle, useScopeRows } from './GroupByView';
import { Workspace } from './Workspace';

/** Pivot table: row dimensions × column dimensions with a value aggregation. */

interface PivotState {
  rowIds: string[];
  columnIds: string[];
  valueId: string | null;
  fn: AggregateFn;
  scope: 'filtered' | 'all';
}

const local = createStore<PivotState>({ rowIds: [], columnIds: [], valueId: null, fn: 'count', scope: 'filtered' });

/** Rows rendered in the HTML table; the export always contains everything. */
const MAX_RENDER_ROWS = 2000;

/** Pivot cells show numbers with thousands separators; exports keep full precision. */
const cellText = (v: CellValue) => (typeof v === 'number' ? formatStat(v, 2) : valueToText(v));
const isNumeric = (v: CellValue) => typeof v === 'number';

function PivotTable({ result }: { result: PivotResult }) {
  const rowDims = result.rowDimensionNames.length ? result.rowDimensionNames : [''];
  const colDims = result.columnDimensionNames;
  const hasCols = colDims.length > 0;
  const headerRows = Math.max(1, colDims.length);
  const shown = result.rows.slice(0, MAX_RENDER_ROWS);

  return (
    <div class="pivot-wrap">
      <table class="pivot" aria-label="Pivot table">
        <thead>
          {Array.from({ length: headerRows }, (_, level) => (
            <tr key={level}>
              {level === 0 &&
                rowDims.map((name, i) => (
                  <th key={`r${i}`} scope="col" rowSpan={headerRows} class="dim">
                    {name || 'Rows'}
                  </th>
                ))}
              {hasCols &&
                result.columnLabels.map((labels, c) => (
                  <th key={c} scope="col" title={`${colDims[level]}: ${labels[level]}`}>
                    {labels[level]}
                  </th>
                ))}
              {level === 0 && (
                <th scope="col" rowSpan={headerRows} class="total">
                  {hasCols ? 'Grand total' : result.valueLabel}
                </th>
              )}
            </tr>
          ))}
        </thead>
        <tbody>
          {shown.map((row, r) => (
            <tr key={r}>
              {(result.rowDimensionNames.length ? row.labels : ['All']).map((label, i) => (
                <th key={i} scope="row" class="dim">
                  {label}
                </th>
              ))}
              {hasCols &&
                row.cells.map((v, c) => (
                  <td key={c} class={isNumeric(v) ? 'num' : undefined}>
                    {cellText(v)}
                  </td>
                ))}
              <td class={`total${isNumeric(row.total) ? ' num' : ''}`}>{cellText(row.total)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row" class="dim" colSpan={rowDims.length}>
              Grand total
            </th>
            {hasCols &&
              result.columnTotals.map((v, c) => (
                <td key={c} class={isNumeric(v) ? 'num' : undefined}>
                  {cellText(v)}
                </td>
              ))}
            <td class={`total${isNumeric(result.grandTotal) ? ' num' : ''}`}>{cellText(result.grandTotal)}</td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

export function PivotView() {
  const dataset = useSelector(store, s => s.dataset);
  const state = useSelector(local, s => s);
  const rows = useScopeRows(state.scope);

  const computed = useMemo(() => {
    if (!dataset) return null;
    const exists = (id: string) => dataset.columns.some(c => c.id === id);
    const rowIds = state.rowIds.filter(exists);
    const columnIds = state.columnIds.filter(exists);
    if (rowIds.length === 0 && columnIds.length === 0) return null;
    const valueId = state.valueId && exists(state.valueId) ? state.valueId : null;
    const t0 = performance.now();
    const result = pivot(dataset, rows, { rowIds, columnIds, valueId, fn: valueId ? state.fn : 'count' });
    return { result, ms: performance.now() - t0 };
  }, [dataset, rows, state.rowIds, state.columnIds, state.valueId, state.fn]);

  if (!dataset) return null;
  const valueColumn = state.valueId ? dataset.columns.find(c => c.id === state.valueId) ?? null : null;

  const side = (
    <div class="panel-section">
      <h3>Pivot table</h3>
      <ColumnPicker dataset={dataset} label="Rows" selected={state.rowIds} exclude={state.columnIds} onChange={rowIds => local.set({ rowIds })} />
      <ColumnPicker dataset={dataset} label="Columns" selected={state.columnIds} exclude={state.rowIds} onChange={columnIds => local.set({ columnIds })} />
      <label class="field">
        <span class="field-label">Value</span>
        <select
          class="select small"
          value={state.valueId ?? ''}
          onChange={e => {
            const valueId = e.currentTarget.value || null;
            const column = valueId ? dataset.columns.find(c => c.id === valueId) ?? null : null;
            const fn: AggregateFn = !column ? 'count' : column.type === 'number' ? 'sum' : 'count';
            local.set({ valueId, fn });
          }}
        >
          <option value="">(count rows)</option>
          {dataset.columns.map(c => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
      </label>
      <label class="field">
        <span class="field-label">Aggregation</span>
        <select class="select small" value={valueColumn ? state.fn : 'count'} disabled={!valueColumn} onChange={e => local.set({ fn: e.currentTarget.value as AggregateFn })}>
          {AGGREGATE_FNS.filter(fn => (valueColumn ? aggregateApplies(fn, valueColumn) : fn === 'count')).map(fn => (
            <option key={fn} value={fn}>
              {AGGREGATE_LABELS[fn]}
            </option>
          ))}
        </select>
      </label>
      <ScopeToggle scope={state.scope} onChange={scope => local.set({ scope })} />
      <button class="btn small" onClick={() => local.set({ rowIds: state.columnIds, columnIds: state.rowIds })} disabled={!computed}>
        <Icon name="refresh" size={14} /> Swap rows and columns
      </button>
    </div>
  );

  const result = computed?.result;
  return (
    <Workspace side={side}>
      <div class="explorer-bar">
        <strong>
          <Icon name="pivot" /> Pivot Table
        </strong>
        {computed && result && (
          <span class="muted">
            {formatCount(result.rows.length)} rows × {formatCount(Math.max(1, result.columnLabels.length))} columns · {result.valueLabel} ·{' '}
            {formatDuration(computed.ms)}
          </span>
        )}
        <span style={{ flex: 1 }} />
        <ExportButton baseName={`${dataset.name}-pivot`} disabled={!result} getDataset={() => (result ? pivotToDataset(result) : null)} />
      </div>
      {result?.truncatedColumns && (
        <div class="callout warn" role="status">
          Showing the first {formatCount(result.columnLabels.length)} of {formatCount(result.totalColumnCombinations)} column combinations. Choose a
          column dimension with fewer distinct values, or filter the data.
        </div>
      )}
      {result && result.rows.length > MAX_RENDER_ROWS && (
        <div class="callout" role="status">
          Showing the first {formatCount(MAX_RENDER_ROWS)} of {formatCount(result.rows.length)} pivot rows. Export to get all rows.
        </div>
      )}
      {result ? (
        <PivotTable result={result} />
      ) : (
        <div class="empty-state">
          <Icon name="pivot" size={32} />
          <p>Add row and/or column dimensions in the side panel to build a pivot table.</p>
        </div>
      )}
    </Workspace>
  );
}
