import { useState } from 'preact/hooks';
import { DATA_TYPES, type DataType } from '../../core/types';
import { TYPE_LABELS } from '../../core/format';
import { applyTransform, moveColumn, setLayout, store, toggleHidden, togglePinned } from '../../state/app';
import { useSelector } from '../../state/store';
import { Icon } from '../components/Icon';
import { cx } from '../util';
import { orderedColumnIds } from './explorerColumns';

/** Column visibility, pinning, order, and type overrides. */
export function ColumnsPanel() {
  const dataset = useSelector(store, s => s.dataset);
  const layout = useSelector(store, s => s.layout);
  const [query, setQuery] = useState('');
  if (!dataset) return null;

  const ids = orderedColumnIds({ dataset, layout }, false);
  const byId = new Map(dataset.columns.map(c => [c.id, c]));
  const hidden = new Set(layout.hidden);
  const pinned = new Set(layout.pinned);
  const shown = ids.filter(id => byId.get(id)!.name.toLowerCase().includes(query.toLowerCase()));

  const changeType = (columnId: string, type: DataType) => void applyTransform({ kind: 'changeType', columnId, type });

  return (
    <div class="panel-section">
      <h3>
        Columns
        <span class="actions">
          <button class="btn small ghost" onClick={() => setLayout({ hidden: [] })} disabled={hidden.size === 0}>
            Show all
          </button>
        </span>
      </h3>
      {dataset.columns.length > 8 && (
        <input class="input small" style={{ marginBottom: 6 }} placeholder="Find a column…" value={query} onInput={e => setQuery(e.currentTarget.value)} aria-label="Find a column" />
      )}
      <ul class="column-list">
        {shown.map(id => {
          const column = byId.get(id)!;
          const index = layout.order.indexOf(id);
          const overridden = column.type !== column.detectedType;
          return (
            <li key={id} class={cx(hidden.has(id) && 'hidden-col')}>
              <input
                type="checkbox"
                checked={!hidden.has(id)}
                onChange={() => toggleHidden(id)}
                aria-label={`Show ${column.name}`}
                title={hidden.has(id) ? 'Show column' : 'Hide column'}
              />
              <span class="name" title={column.name}>
                {column.name}
              </span>
              <select
                class="select small"
                style={{ width: 84, flex: 'none' }}
                value={column.type}
                onChange={e => changeType(id, e.currentTarget.value as DataType)}
                aria-label={`Data type of ${column.name}`}
                title={overridden ? `Detected as ${TYPE_LABELS[column.detectedType]}; changed by you` : 'Detected type — change to override'}
              >
                {DATA_TYPES.map(t => (
                  <option key={t} value={t}>
                    {TYPE_LABELS[t]}
                    {t === column.detectedType && overridden ? ' (detected)' : ''}
                  </option>
                ))}
              </select>
              <button
                class={cx('icon-btn', pinned.has(id) && 'active')}
                onClick={() => togglePinned(id)}
                aria-pressed={pinned.has(id)}
                aria-label={`${pinned.has(id) ? 'Unpin' : 'Pin'} ${column.name}`}
                title={pinned.has(id) ? 'Unpin' : 'Pin to the left'}
              >
                <Icon name="pin" size={14} />
              </button>
              <button class="icon-btn" disabled={index <= 0} onClick={() => moveColumn(id, index - 1)} aria-label={`Move ${column.name} left`} title="Move left">
                <Icon name="arrowUp" size={14} />
              </button>
              <button
                class="icon-btn"
                disabled={index < 0 || index >= layout.order.length - 1}
                onClick={() => moveColumn(id, index + 1)}
                aria-label={`Move ${column.name} right`}
                title="Move right"
              >
                <Icon name="arrowDown" size={14} />
              </button>
            </li>
          );
        })}
      </ul>
      <p class="hint" style={{ marginTop: 8 }}>
        Changing a type is a transformation, so it can be undone. Values that don’t fit the new type are shown in red.
      </p>
    </div>
  );
}
