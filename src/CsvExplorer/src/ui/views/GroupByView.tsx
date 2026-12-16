import { useMemo, useRef } from 'preact/hooks';
import { AGGREGATE_FNS, AGGREGATE_LABELS, aggregateApplies, groupBy, type AggregateFn, type Aggregation } from '../../core/aggregate';
import { formatCount, formatDuration, TYPE_BADGES } from '../../core/format';
import type { Dataset } from '../../core/types';
import { store } from '../../state/app';
import { createStore, useSelector } from '../../state/store';
import { ExportButton } from '../components/ExportButton';
import { Icon } from '../components/Icon';
import { ResultGrid } from '../components/ResultGrid';
import { Workspace } from './Workspace';

/** Group By: group the (filtered) rows by columns and aggregate others. */

interface AggRow extends Aggregation {
  key: number;
}

interface GroupState {
  groupIds: string[];
  aggs: AggRow[];
  scope: 'filtered' | 'all';
}

let aggKey = 0;
const local = createStore<GroupState>({ groupIds: [], aggs: [{ key: ++aggKey, columnId: null, fn: 'count' }], scope: 'filtered' });

export function ColumnPicker(props: {
  dataset: Dataset;
  selected: string[];
  onChange: (ids: string[]) => void;
  label: string;
  exclude?: string[];
}) {
  const { dataset, selected } = props;
  const available = dataset.columns.filter(c => !selected.includes(c.id) && !props.exclude?.includes(c.id));
  return (
    <div class="field">
      <span class="field-label">{props.label}</span>
      {selected.length > 0 && (
        <ul class="column-list" aria-label={props.label}>
          {selected.map((id, i) => {
            const column = dataset.columns.find(c => c.id === id);
            if (!column) return null;
            return (
              <li key={id}>
                <span class={`badge ${column.type}`}>{TYPE_BADGES[column.type]}</span>
                <span class="name">{column.name}</span>
                <button
                  class="icon-btn"
                  title="Move up"
                  aria-label={`Move ${column.name} up`}
                  disabled={i === 0}
                  onClick={() => {
                    const next = [...selected];
                    [next[i - 1], next[i]] = [next[i], next[i - 1]];
                    props.onChange(next);
                  }}
                >
                  <Icon name="arrowUp" size={14} />
                </button>
                <button class="icon-btn" title="Remove" aria-label={`Remove ${column.name}`} onClick={() => props.onChange(selected.filter(s => s !== id))}>
                  <Icon name="x" size={14} />
                </button>
              </li>
            );
          })}
        </ul>
      )}
      <select
        class="select small"
        aria-label={`Add to ${props.label}`}
        value=""
        onChange={e => {
          const id = e.currentTarget.value;
          if (id) props.onChange([...selected, id]);
          e.currentTarget.value = '';
        }}
      >
        <option value="">+ Add column…</option>
        {available.map(c => (
          <option key={c.id} value={c.id}>
            {c.name}
          </option>
        ))}
      </select>
    </div>
  );
}

export function ScopeToggle(props: { scope: 'filtered' | 'all'; onChange: (scope: 'filtered' | 'all') => void }) {
  const dataset = useSelector(store, s => s.dataset)!;
  const filtered = useSelector(store, s => s.filtered);
  return (
    <div class="field">
      <span class="field-label">Rows</span>
      <div class="segmented" role="group" aria-label="Rows to use">
        <button aria-pressed={props.scope === 'filtered'} onClick={() => props.onChange('filtered')}>
          Filtered ({formatCount(filtered.length)})
        </button>
        <button aria-pressed={props.scope === 'all'} onClick={() => props.onChange('all')}>
          All ({formatCount(dataset.rowCount)})
        </button>
      </div>
    </div>
  );
}

export function useScopeRows(scope: 'filtered' | 'all'): ArrayLike<number> {
  const dataset = useSelector(store, s => s.dataset);
  const filtered = useSelector(store, s => s.filtered);
  return useMemo(() => {
    if (!dataset) return filtered;
    if (scope === 'filtered') return filtered;
    const all = new Uint32Array(dataset.rowCount);
    for (let i = 0; i < all.length; i++) all[i] = i;
    return all;
  }, [dataset, filtered, scope]);
}

export function GroupByView() {
  const dataset = useSelector(store, s => s.dataset);
  const state = useSelector(local, s => s);
  const rows = useScopeRows(state.scope);
  const shownRows = useRef<Uint32Array | undefined>(undefined);
  const { result, error } = useMemo(() => {
    if (!dataset) return { result: null, error: null };
    const groupIds = state.groupIds.filter(id => dataset.columns.some(c => c.id === id));
    const aggs = state.aggs.filter(a => a.columnId === null || dataset.columns.some(c => c.id === a.columnId));
    if (aggs.length === 0 && groupIds.length === 0) return { result: null, error: null };
    try {
      const t0 = performance.now();
      const r = groupBy(dataset, rows, groupIds, aggs);
      return { result: { ...r, ms: performance.now() - t0 }, error: null };
    } catch (e) {
      return { result: null, error: e instanceof Error ? e.message : String(e) };
    }
  }, [dataset, rows, state.groupIds, state.aggs]);

  if (!dataset) return null;

  const updateAgg = (key: number, patch: Partial<Aggregation>) =>
    local.set(s => ({
      aggs: s.aggs.map(a => {
        if (a.key !== key) return a;
        const next = { ...a, ...patch };
        const column = next.columnId ? dataset.columns.find(c => c.id === next.columnId) ?? null : null;
        if (!aggregateApplies(next.fn, column)) next.fn = column ? 'countDistinct' : 'count';
        return next;
      }),
    }));

  const side = (
    <div class="panel-section">
      <h3>Group by</h3>
      <ColumnPicker dataset={dataset} label="Group columns" selected={state.groupIds} onChange={groupIds => local.set({ groupIds })} />
      <div class="field">
        <span class="field-label">Aggregations</span>
        {state.aggs.map(agg => {
          const column = agg.columnId ? dataset.columns.find(c => c.id === agg.columnId) ?? null : null;
          return (
            <div class="filter-card" key={agg.key}>
              <div class="field-row">
                <select
                  class="select small"
                  aria-label="Aggregation"
                  value={agg.fn}
                  onChange={e => updateAgg(agg.key, { fn: e.currentTarget.value as AggregateFn })}
                >
                  {AGGREGATE_FNS.filter(fn => aggregateApplies(fn, column) || (fn === 'count' && column)).map(fn => (
                    <option key={fn} value={fn}>
                      {AGGREGATE_LABELS[fn]}
                    </option>
                  ))}
                </select>
                <button
                  class="icon-btn"
                  aria-label="Remove aggregation"
                  title="Remove"
                  onClick={() => local.set(s => ({ aggs: s.aggs.filter(a => a.key !== agg.key) }))}
                >
                  <Icon name="x" size={14} />
                </button>
              </div>
              <select
                class="select small"
                aria-label="Column to aggregate"
                value={agg.columnId ?? ''}
                onChange={e => updateAgg(agg.key, { columnId: e.currentTarget.value || null })}
              >
                <option value="">(all rows)</option>
                {dataset.columns.map(c => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </div>
          );
        })}
        <button
          class="btn small"
          onClick={() => {
            const firstNumber = dataset.columns.find(c => c.type === 'number');
            local.set(s => ({
              aggs: [...s.aggs, { key: ++aggKey, columnId: firstNumber?.id ?? null, fn: firstNumber ? 'sum' : 'count' }],
            }));
          }}
        >
          <Icon name="plus" size={14} /> Add aggregation
        </button>
      </div>
      <ScopeToggle scope={state.scope} onChange={scope => local.set({ scope })} />
    </div>
  );

  return (
    <Workspace side={side}>
      <div class="explorer-bar">
        <strong>
          <Icon name="sigma" /> Group By
        </strong>
        {result && (
          <span class="muted">
            {formatCount(result.groups)} group{result.groups === 1 ? '' : 's'} from {formatCount(rows.length)} rows · {formatDuration(result.ms)}
          </span>
        )}
        <span style={{ flex: 1 }} />
        <ExportButton
          baseName={`${dataset.name}-grouped`}
          disabled={!result}
          getDataset={() => result?.dataset ?? null}
          getRows={() => shownRows.current}
        />
      </div>
      {error && (
        <div class="callout error" role="alert">
          {error}
        </div>
      )}
      {result ? (
        <ResultGrid dataset={result.dataset} ariaLabel="Group by results" onRowsChange={r => (shownRows.current = r)} />
      ) : (
        <div class="empty-state">
          <Icon name="sigma" size={32} />
          <p>Choose columns to group by and add aggregations in the side panel.</p>
        </div>
      )}
    </Workspace>
  );
}
