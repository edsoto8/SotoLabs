import { useMemo, useState } from 'preact/hooks';
import {
  defaultOperator,
  operatorInfo,
  operatorsFor,
  type FilterCondition,
  type FilterOperator,
} from '../../core/filter';
import type { Column, Dataset } from '../../core/types';
import { addFilter, clearFilters, removeFilter, setFilters, store, updateFilter } from '../../state/app';
import { useSelector } from '../../state/store';
import { Icon } from '../components/Icon';

let nextId = 1;
export const newFilterId = () => `f${Date.now().toString(36)}${nextId++}`;

const distinctCache = new WeakMap<Column, { value: string; count: number }[]>();

/** Most frequent distinct values of a column ('' = empty), for the "is one of" filter. */
export function distinctValues(column: Column, limit = 1000): { value: string; count: number }[] {
  let cached = distinctCache.get(column);
  if (!cached) {
    const counts = new Map<string, number>();
    for (let i = 0; i < column.raw.length; i++) {
      const key = column.nulls[i] ? '' : column.raw[i].trim();
      counts.set(key, (counts.get(key) ?? 0) + 1);
    }
    cached = [...counts.entries()]
      .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
      .map(([value, count]) => ({ value, count }));
    distinctCache.set(column, cached);
  }
  return cached.slice(0, limit);
}

function ValueSet({ column, condition }: { column: Column; condition: FilterCondition }) {
  const [query, setQuery] = useState('');
  const all = useMemo(() => distinctValues(column), [column]);
  const selected = new Set(condition.values ?? []);
  const shown = all.filter(v => v.value.toLowerCase().includes(query.toLowerCase())).slice(0, 300);
  const toggle = (value: string) => {
    const next = new Set(selected);
    if (next.has(value)) next.delete(value);
    else next.add(value);
    updateFilter({ ...condition, values: [...next] });
  };
  return (
    <div style={{ marginTop: 6 }}>
      <div class="field-row" style={{ marginBottom: 4 }}>
        <input class="input small" placeholder="Search values…" value={query} onInput={e => setQuery(e.currentTarget.value)} aria-label="Search values" />
        <button class="btn small ghost" onClick={() => updateFilter({ ...condition, values: shown.map(v => v.value) })}>
          All
        </button>
        <button class="btn small ghost" onClick={() => updateFilter({ ...condition, values: [] })}>
          None
        </button>
      </div>
      <ul class="select-list" aria-label={`Values of ${column.name}`}>
        {shown.map(v => (
          <li key={v.value}>
            <label>
              <input type="checkbox" checked={selected.has(v.value)} onChange={() => toggle(v.value)} />
              <span class={v.value === '' ? 'muted' : undefined}>{v.value === '' ? '(empty)' : v.value}</span>
              <span class="count">{v.count.toLocaleString('en-US')}</span>
            </label>
          </li>
        ))}
      </ul>
      {all.length >= 1000 && <p class="hint">Showing the 1,000 most frequent values.</p>}
    </div>
  );
}

function ConditionCard({ dataset, condition }: { dataset: Dataset; condition: FilterCondition }) {
  const column = dataset.columns.find(c => c.id === condition.columnId);
  if (!column) return null;
  const operators = operatorsFor(column.type);
  const info = operatorInfo(condition.operator);
  const inputType = column.type === 'date' ? 'date' : column.type === 'number' ? 'text' : 'text';
  const placeholder = column.type === 'number' ? 'Number' : column.type === 'date' ? '' : 'Text';

  const setColumn = (columnId: string) => {
    const next = dataset.columns.find(c => c.id === columnId)!;
    updateFilter({ id: condition.id, columnId, operator: defaultOperator(next.type) });
  };
  const setOperator = (operator: FilterOperator) => updateFilter({ ...condition, operator });

  return (
    <div class="filter-card">
      <div class="field-row">
        <select class="select small" value={condition.columnId} onChange={e => setColumn(e.currentTarget.value)} aria-label="Filter column">
          {dataset.columns.map(c => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        <button class="icon-btn" onClick={() => removeFilter(condition.id)} aria-label="Remove filter" title="Remove filter">
          <Icon name="x" size={14} />
        </button>
      </div>
      <div class="field-row">
        <select class="select small" value={condition.operator} onChange={e => setOperator(e.currentTarget.value as FilterOperator)} aria-label="Condition">
          {operators.map(o => (
            <option key={o.operator} value={o.operator}>
              {o.label}
            </option>
          ))}
        </select>
      </div>
      {(info.arity === 1 || info.arity === 2) && (
        <div class="field-row">
          <input
            class="input small"
            type={inputType as 'text'}
            inputMode={column.type === 'number' ? 'decimal' : undefined}
            placeholder={placeholder}
            value={condition.value ?? ''}
            aria-label="Value"
            onInput={e => updateFilter({ ...condition, value: e.currentTarget.value })}
          />
          {info.arity === 2 && (
            <>
              <span class="muted">and</span>
              <input
                class="input small"
                type={inputType as 'text'}
                placeholder={placeholder}
                value={condition.value2 ?? ''}
                aria-label="Second value"
                onInput={e => updateFilter({ ...condition, value2: e.currentTarget.value })}
              />
            </>
          )}
        </div>
      )}
      {info.arity === 'set' && <ValueSet column={column} condition={condition} />}
    </div>
  );
}

export function FiltersPanel({ focusColumnId }: { focusColumnId?: string | null }) {
  const dataset = useSelector(store, s => s.dataset);
  const filters = useSelector(store, s => s.filters);
  if (!dataset) return null;

  const add = (columnId?: string) => {
    const column = dataset.columns.find(c => c.id === (columnId ?? focusColumnId)) ?? dataset.columns[0];
    if (!column) return;
    addFilter({ id: newFilterId(), columnId: column.id, operator: defaultOperator(column.type) });
  };

  return (
    <div class="panel-section">
      <h3>
        Filters
        <span class="actions">
          {filters.conditions.length > 0 && (
            <button class="btn small ghost" onClick={clearFilters}>
              Clear all
            </button>
          )}
        </span>
      </h3>
      {filters.conditions.length > 1 && (
        <div class="logic-row">
          <span class="hint">Show rows that match</span>
          <div class="segmented" role="group" aria-label="Combine filters with">
            <button aria-pressed={filters.logic === 'and'} onClick={() => setFilters({ ...filters, logic: 'and' })}>
              all (AND)
            </button>
            <button aria-pressed={filters.logic === 'or'} onClick={() => setFilters({ ...filters, logic: 'or' })}>
              any (OR)
            </button>
          </div>
        </div>
      )}
      {filters.conditions.map(c => (
        <ConditionCard key={c.id} dataset={dataset} condition={c} />
      ))}
      {filters.conditions.length === 0 && <p class="hint">No filters yet. Filters narrow the grid, profiles, charts and exports of “filtered rows”.</p>}
      <button class="btn small" onClick={() => add()} disabled={dataset.columns.length === 0}>
        <Icon name="plus" size={14} /> Add filter
      </button>
    </div>
  );
}
