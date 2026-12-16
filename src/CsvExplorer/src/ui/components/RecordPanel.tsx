import { useLayoutEffect, useMemo, useRef, useState } from 'preact/hooks';
import { sanitizeForSpreadsheet } from '../../core/export';
import { TYPE_BADGES, TYPE_LABELS } from '../../core/format';
import type { Column, Dataset } from '../../core/types';
import { getState } from '../../state/app';
import { copyText, cx } from '../util';
import type { GridColumn } from './DataGrid';
import { Icon } from './Icon';

/**
 * Record view: each row of the current view as a card listing its fields,
 * in a vertical list you scroll through. Cards all have the same height, so
 * only the ones in view are rendered. Values are set as text, never HTML.
 */

export interface RecordPanelProps {
  dataset: Dataset;
  /** Fields to show, in grid order (visible columns). */
  columns: GridColumn[];
  /** Dataset row indices in display order (filtered and sorted). */
  view: Uint32Array;
  /** The current record (dataset row index), or null for the first one. */
  activeRow: number | null;
  /** Called when the user moves to another record; `position` is its index in `view`. */
  onActivate: (rowId: number, position: number) => void;
  selectedRows: ReadonlySet<number>;
  onSelectedRowsChange: (rows: Set<number>) => void;
  onClose: () => void;
}

export const FIELD_HEIGHT = 28;
const CARD_HEADER = 38;
const CARD_PADDING = 8;
const CARD_GAP = 10;
const LIST_PADDING = 10;
const SEGMENT_BUTTON = 44;
/** Keep the scroll height well under browser limits (~16M px in some browsers). */
const MAX_SEGMENT_PX = 8_000_000;
const OVERSCAN = 2;

export function cardHeight(fields: number): number {
  return CARD_HEADER + Math.max(1, fields) * FIELD_HEIGHT + CARD_PADDING + CARD_GAP;
}

const count = (n: number) => n.toLocaleString('en-US');

export function RecordPanel(props: RecordPanelProps) {
  const { dataset, columns, view } = props;
  const listRef = useRef<HTMLDivElement>(null);
  const [scrollTop, setScrollTop] = useState(0);
  const [viewportHeight, setViewportHeight] = useState(600);

  const fields = useMemo(() => {
    const byId = new Map(dataset.columns.map(c => [c.id, c]));
    return columns.map(c => byId.get(c.id)).filter((c): c is Column => c !== undefined);
  }, [dataset, columns]);

  const total = view.length;
  const found = useMemo(() => (props.activeRow === null ? -1 : view.indexOf(props.activeRow)), [view, props.activeRow]);
  const position = total === 0 ? -1 : Math.max(0, found);
  const cardH = cardHeight(fields.length);

  // Very long views are shown in segments so the list stays within the
  // browser's maximum scroll height; the segment follows the current record.
  const segmentSize = Math.max(1, Math.min(2000, Math.floor(MAX_SEGMENT_PX / cardH)));
  const segmentStart = position < 0 ? 0 : Math.floor(position / segmentSize) * segmentSize;
  const segmentEnd = Math.min(total, segmentStart + segmentSize);
  const topOffset = LIST_PADDING + (segmentStart > 0 ? SEGMENT_BUTTON : 0);
  const contentHeight = topOffset + (segmentEnd - segmentStart) * cardH + (segmentEnd < total ? SEGMENT_BUTTON : 0) + LIST_PADDING;

  useLayoutEffect(() => {
    const node = listRef.current;
    if (!node) return;
    const update = () => setViewportHeight(node.clientHeight);
    update();
    const observer = new ResizeObserver(update);
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  // Bring the current record into view when it changes (from here or from the grid).
  useLayoutEffect(() => {
    const node = listRef.current;
    if (!node || position < 0) return;
    const top = topOffset + (position - segmentStart) * cardH;
    const bottom = top + cardH - CARD_GAP;
    // Out of view (even partly): line the card up at the top of the list.
    if (top < node.scrollTop || bottom > node.scrollTop + node.clientHeight) node.scrollTop = top - LIST_PADDING;
    setScrollTop(node.scrollTop);
  }, [position, segmentStart, cardH, topOffset]);

  const frame = useRef(0);
  const onScroll = () => {
    cancelAnimationFrame(frame.current);
    frame.current = requestAnimationFrame(() => setScrollTop(listRef.current?.scrollTop ?? 0));
  };

  const go = (target: number) => {
    if (total === 0) return;
    const p = Math.max(0, Math.min(total - 1, target));
    props.onActivate(view[p], p);
  };

  const onKeyDown = (e: KeyboardEvent) => {
    if (e.target !== listRef.current) return;
    const page = Math.max(1, Math.floor(viewportHeight / cardH));
    const moves: Record<string, number> = {
      ArrowDown: position + 1,
      ArrowUp: position - 1,
      j: position + 1,
      k: position - 1,
      PageDown: position + page,
      PageUp: position - page,
      Home: 0,
      End: total - 1,
    };
    if (!(e.key in moves) || e.ctrlKey || e.metaKey || e.altKey) return;
    e.preventDefault();
    go(moves[e.key]);
  };

  const copyRecord = () => {
    if (position < 0) return;
    const row = view[position];
    const safe = getState().safeExport;
    const lines = fields.map(c => `${c.name}\t${safe ? sanitizeForSpreadsheet(c.raw[row]) : c.raw[row]}`);
    void copyText(lines.join('\n'), `Copied record ${count(row + 1)}.`);
  };

  const toggleSelected = (row: number) => {
    const next = new Set(props.selectedRows);
    if (next.has(row)) next.delete(row);
    else next.add(row);
    props.onSelectedRowsChange(next);
  };

  // Cards in view.
  const first = Math.max(segmentStart, segmentStart + Math.floor((scrollTop - topOffset) / cardH) - OVERSCAN);
  const last = Math.min(segmentEnd, segmentStart + Math.ceil((scrollTop + viewportHeight - topOffset) / cardH) + OVERSCAN);
  const cards = [];
  for (let p = Math.max(first, segmentStart); p < last; p++) {
    const row = view[p];
    const active = p === position;
    const selected = props.selectedRows.has(row);
    cards.push(
      <div
        key={row}
        class={cx('record-card', active && 'active', selected && 'selected')}
        style={{ top: topOffset + (p - segmentStart) * cardH, height: cardH - CARD_GAP }}
        role="listitem"
        aria-current={active ? 'true' : undefined}
        aria-label={`Record ${count(row + 1)}, ${count(p + 1)} of ${count(total)}`}
        data-row={row}
        onClick={e => {
          if ((e.target as HTMLElement).closest('input, button')) return;
          if (!active) props.onActivate(row, p);
        }}
      >
        <header class="record-card-head" style={{ height: CARD_HEADER }}>
          <span class="record-title">Record {count(row + 1)}</span>
          <span class="hint">
            {count(p + 1)} of {count(total)}
          </span>
          <span class="grow" />
          <label class="record-select" title="Select this row">
            <input type="checkbox" checked={selected} onChange={() => toggleSelected(row)} aria-label={`Select record ${count(row + 1)}`} />
            <span>Select</span>
          </label>
        </header>
        <dl class="record-fields">
          {fields.map(column => {
            const raw = column.raw[row];
            const isNull = column.nulls[row] === 1;
            const invalid = !isNull && column.num !== null && Number.isNaN(column.num[row]);
            return (
              <div key={column.id} class="record-field" style={{ height: FIELD_HEIGHT }}>
                <dt title={`${column.name} (${TYPE_LABELS[column.type]})`}>
                  <span class={`badge ${column.type}`} aria-hidden="true">
                    {TYPE_BADGES[column.type]}
                  </span>
                  <span class="record-name">{column.name}</span>
                </dt>
                <dd
                  class={cx(column.type === 'number' && !invalid && 'num', isNull && 'null', invalid && 'invalid')}
                  title={invalid ? `Not a valid ${TYPE_LABELS[column.type].toLowerCase()}: ${raw}` : raw.length > 30 ? raw.slice(0, 1000) : undefined}
                >
                  {isNull ? (raw === '' ? 'empty' : raw) : raw}
                </dd>
              </div>
            );
          })}
          {fields.length === 0 && <p class="hint">All columns are hidden. Show some in the Columns panel.</p>}
        </dl>
      </div>,
    );
  }

  const current = position >= 0 ? view[position] : -1;

  return (
    <aside class="record-panel" aria-label="Record view">
      <div class="record-toolbar">
        <Icon name="card" size={14} />
        <strong>Record view</strong>
        <span class="hint record-position" aria-live="polite" data-testid="record-position">
          {total === 0 ? 'No records' : `${count(position + 1)} of ${count(total)}`}
        </span>
        <span class="grow" />
        <button class="icon-btn" onClick={() => go(position - 1)} disabled={position <= 0} aria-label="Previous record" title="Previous record (↑)">
          <Icon name="arrowUp" />
        </button>
        <button class="icon-btn" onClick={() => go(position + 1)} disabled={position < 0 || position >= total - 1} aria-label="Next record" title="Next record (↓)">
          <Icon name="arrowDown" />
        </button>
        <button class="icon-btn" onClick={copyRecord} disabled={position < 0} aria-label="Copy record" title="Copy this record as field/value lines">
          <Icon name="copy" />
        </button>
        <button class="icon-btn" onClick={props.onClose} aria-label="Close record view" title="Close record view">
          <Icon name="x" />
        </button>
      </div>
      {found < 0 && props.activeRow !== null && total > 0 && (
        <p class="record-note">The selected row is hidden by the current filters, so the first record is shown.</p>
      )}
      <div
        ref={listRef}
        class="record-list"
        role="list"
        tabIndex={0}
        aria-label={`Records${current >= 0 ? `, current record ${count(current + 1)}` : ''}. Use the arrow keys to move between records.`}
        onScroll={onScroll}
        onKeyDown={onKeyDown}
      >
        {total === 0 ? (
          <div class="record-empty">No rows match the current filters and search.</div>
        ) : (
          <div class="record-content" style={{ height: contentHeight }}>
            {segmentStart > 0 && (
              <button class="btn small record-segment" style={{ top: LIST_PADDING }} onClick={() => go(segmentStart - 1)}>
                <Icon name="arrowUp" size={14} /> Show records {count(Math.max(1, segmentStart - segmentSize + 1))}–{count(segmentStart)}
              </button>
            )}
            {cards}
            {segmentEnd < total && (
              <button class="btn small record-segment" style={{ top: topOffset + (segmentEnd - segmentStart) * cardH }} onClick={() => go(segmentEnd)}>
                <Icon name="arrowDown" size={14} /> Show records {count(segmentEnd + 1)}–{count(Math.min(total, segmentEnd + segmentSize))}
              </button>
            )}
          </div>
        )}
      </div>
    </aside>
  );
}
