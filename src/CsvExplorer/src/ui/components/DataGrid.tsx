import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'preact/hooks';
import type { Column, DataType, Dataset, SortSpec } from '../../core/types';
import { sanitizeForSpreadsheet } from '../../core/export';
import { TYPE_BADGES, TYPE_LABELS } from '../../core/format';
import { getState } from '../../state/app';
import { copyText, cx } from '../util';
import { Icon } from './Icon';

/**
 * Virtualised data grid. Only the rows and columns in view are rendered, so it
 * scrolls smoothly through hundreds of thousands of rows. Cell content is set
 * as text (never HTML), so imported values cannot inject markup or scripts.
 */

export interface GridColumn {
  id: string;
  name: string;
  type: DataType;
  width: number;
  pinned: boolean;
}

export interface DataGridProps {
  dataset: Dataset;
  /** Columns in display order; pinned columns must come first. */
  columns: GridColumn[];
  /** Dataset row indices to show, in order. */
  rows: Uint32Array;
  ariaLabel: string;
  sort?: readonly SortSpec[];
  onSort?: (columnId: string, additive: boolean) => void;
  onResize?: (columnId: string, width: number) => void;
  /** Moves `columnId` before `beforeId` (null = to the end). */
  onReorder?: (columnId: string, beforeId: string | null) => void;
  onColumnMenu?: (columnId: string, anchor: { x: number; y: number }) => void;
  selectedRows?: ReadonlySet<number>;
  onSelectedRowsChange?: (rows: Set<number>) => void;
  /** Called with the number of selected cells (0 when none). */
  onCellSelection?: (cells: number) => void;
  emptyMessage?: string;
  /** Show the dataset row number (default) or the position in `rows`. */
  rowNumbers?: 'dataset' | 'position';
  /** Dataset row shown as the current record (outlined). */
  activeRow?: number | null;
  /** Called with the dataset row the user moved to (click or keyboard). */
  onActiveRowChange?: (rowId: number) => void;
  /** Called when the user opens a row: Enter or double-click. */
  onRowActivate?: (rowId: number) => void;
  /** Scrolls this dataset row into view; change `seq` to repeat the request. */
  revealRow?: { rowId: number; seq: number } | null;
}

export const ROW_HEIGHT = 26;
const HEADER_HEIGHT = 32;
const OVERSCAN_ROWS = 6;
const MIN_WIDTH = 50;

/** A starting width for a column based on its name and first values. */
export function defaultColumnWidth(column: Column): number {
  // Header: type badge + name + sort indicator + menu button.
  const header = column.name.length * 7.8 + 96;
  let longest = 0;
  const n = Math.min(column.raw.length, 200);
  for (let i = 0; i < n; i++) {
    const len = column.raw[i].length;
    if (len > longest) longest = len;
  }
  return Math.round(Math.max(80, Math.min(320, Math.max(header, longest * 7.2 + 24))));
}

interface CellPos {
  r: number;
  c: number;
}

interface Range {
  anchor: CellPos;
  focus: CellPos;
}

/** A value for tab-separated clipboard text; spreadsheet-safe mode neutralises formulas like the exports do. */
function tsvField(value: string, safe: boolean): string {
  const text = safe ? sanitizeForSpreadsheet(value) : value;
  return /[\t\n\r"]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

export function DataGrid(props: DataGridProps) {
  const { dataset, columns, rows } = props;
  const scrollRef = useRef<HTMLDivElement>(null);
  const [viewport, setViewport] = useState({ width: 800, height: 400 });
  const [scroll, setScroll] = useState({ top: 0, left: 0 });
  const [range, setRange] = useState<Range | null>(null);
  const [liveWidths, setLiveWidths] = useState<Record<string, number>>({});
  const [drag, setDrag] = useState<{ id: string; target: string | null; after: boolean } | null>(null);
  const selectingRef = useRef(false);
  const lastRowClick = useRef<number | null>(null);

  const columnById = useMemo(() => new Map(dataset.columns.map(c => [c.id, c])), [dataset]);

  // Reset the cell selection when the data, the rows shown or the column layout
  // change: the range holds positions, which would then point at other cells.
  const columnKey = columns.map(c => c.id).join('\u0001');
  useEffect(() => {
    setRange(null);
    lastRowClick.current = null;
  }, [dataset, rows, columnKey]);
  useEffect(() => props.onCellSelection?.(range ? (Math.abs(range.focus.r - range.anchor.r) + 1) * (Math.abs(range.focus.c - range.anchor.c) + 1) : 0), [range]);

  useLayoutEffect(() => {
    const node = scrollRef.current;
    if (!node) return;
    const update = () => setViewport({ width: node.clientWidth, height: node.clientHeight });
    update();
    const observer = new ResizeObserver(update);
    observer.observe(node);
    return () => observer.disconnect();
  }, []);

  // Keep the scroll position valid when the number of rows shrinks.
  useEffect(() => {
    const node = scrollRef.current;
    if (node && node.scrollTop > rows.length * ROW_HEIGHT) node.scrollTop = 0;
  }, [rows]);

  useLayoutEffect(() => {
    const node = scrollRef.current;
    const reveal = props.revealRow;
    if (!node || !reveal) return;
    const index = rows.indexOf(reveal.rowId);
    if (index < 0) return;
    const bodyView = node.clientHeight - HEADER_HEIGHT;
    const top = index * ROW_HEIGHT;
    if (top < node.scrollTop) node.scrollTop = top;
    else if (top + ROW_HEIGHT > node.scrollTop + bodyView) node.scrollTop = top + ROW_HEIGHT - bodyView;
  }, [props.revealRow, rows]);

  const frame = useRef(0);
  const onScroll = () => {
    cancelAnimationFrame(frame.current);
    frame.current = requestAnimationFrame(() => {
      const node = scrollRef.current;
      if (node) setScroll({ top: node.scrollTop, left: node.scrollLeft });
    });
  };

  // ------------------------------------------------------------------ layout

  const rowNumberWidth = Math.max(44, String(dataset.rowCount).length * 7 + 18);
  const widths = columns.map(c => liveWidths[c.id] ?? c.width);
  const starts: number[] = [];
  let x = rowNumberWidth;
  for (const w of widths) {
    starts.push(x);
    x += w;
  }
  const totalWidth = x;
  const pinnedCount = columns.findIndex(c => !c.pinned) === -1 ? columns.length : columns.findIndex(c => !c.pinned);
  const pinnedEnd = pinnedCount > 0 ? starts[pinnedCount - 1] + widths[pinnedCount - 1] : rowNumberWidth;

  // Scrolling columns that are in view.
  let firstCol = pinnedCount;
  while (firstCol < columns.length && starts[firstCol] + widths[firstCol] < scroll.left + pinnedEnd) firstCol++;
  let lastCol = firstCol;
  while (lastCol < columns.length && starts[lastCol] < scroll.left + viewport.width) lastCol++;
  firstCol = Math.max(pinnedCount, firstCol - 1);
  lastCol = Math.min(columns.length, lastCol + 1);
  const leadingSpace = firstCol < columns.length ? starts[firstCol] - pinnedEnd : 0;
  const renderedCols: number[] = [];
  for (let i = 0; i < pinnedCount; i++) renderedCols.push(i);
  for (let i = firstCol; i < lastCol; i++) renderedCols.push(i);

  const bodyHeight = rows.length * ROW_HEIGHT;
  const firstRow = Math.max(0, Math.floor(scroll.top / ROW_HEIGHT) - OVERSCAN_ROWS);
  const lastRow = Math.min(rows.length, Math.ceil((scroll.top + viewport.height) / ROW_HEIGHT) + OVERSCAN_ROWS);

  const sortIndex = new Map((props.sort ?? []).map((s, i) => [s.columnId, { ...s, order: i + 1 }]));

  // ------------------------------------------------------------------ selection

  const inRange = (r: number, c: number) => {
    if (!range) return false;
    const { anchor, focus } = range;
    return (
      r >= Math.min(anchor.r, focus.r) && r <= Math.max(anchor.r, focus.r) &&
      c >= Math.min(anchor.c, focus.c) && c <= Math.max(anchor.c, focus.c)
    );
  };

  const scrollIntoView = useCallback(
    (pos: CellPos) => {
      const node = scrollRef.current;
      if (!node) return;
      const bodyView = node.clientHeight - HEADER_HEIGHT;
      const top = pos.r * ROW_HEIGHT;
      if (top < node.scrollTop) node.scrollTop = top;
      else if (top + ROW_HEIGHT > node.scrollTop + bodyView) node.scrollTop = top + ROW_HEIGHT - bodyView;
      if (pos.c >= pinnedCount) {
        const left = starts[pos.c] - pinnedEnd;
        const right = starts[pos.c] + widths[pos.c];
        if (left < node.scrollLeft) node.scrollLeft = left;
        else if (right > node.scrollLeft + node.clientWidth) node.scrollLeft = right - node.clientWidth;
      }
    },
    [starts, widths, pinnedCount, pinnedEnd],
  );

  const copySelection = () => {
    const visible = columns.map(c => columnById.get(c.id)).filter((c): c is Column => c !== undefined);
    const safe = getState().safeExport;
    if (range && visible.length && rows.length) {
      const r0 = Math.min(range.anchor.r, range.focus.r);
      const r1 = Math.min(rows.length - 1, Math.max(range.anchor.r, range.focus.r));
      const c0 = Math.min(range.anchor.c, range.focus.c);
      const c1 = Math.min(visible.length - 1, Math.max(range.anchor.c, range.focus.c));
      const lines: string[] = [];
      for (let r = r0; r <= r1; r++) {
        const cells: string[] = [];
        for (let c = c0; c <= c1; c++) cells.push(tsvField(visible[c].raw[rows[r]], safe));
        lines.push(cells.join('\t'));
      }
      const count = (r1 - r0 + 1) * (c1 - c0 + 1);
      void copyText(lines.join('\n'), `Copied ${count.toLocaleString('en-US')} cell${count === 1 ? '' : 's'}.`);
      return;
    }
    const selected = props.selectedRows;
    if (selected && selected.size > 0) {
      const lines = [visible.map(c => tsvField(c.name, safe)).join('\t')];
      for (let i = 0; i < rows.length; i++) {
        if (selected.has(rows[i])) lines.push(visible.map(c => tsvField(c.raw[rows[i]], safe)).join('\t'));
      }
      void copyText(lines.join('\n'), `Copied ${(lines.length - 1).toLocaleString('en-US')} selected rows.`);
    }
  };

  const onKeyDown = (e: KeyboardEvent) => {
    const mod = e.ctrlKey || e.metaKey;
    if (mod && e.key.toLowerCase() === 'c') {
      e.preventDefault();
      copySelection();
      return;
    }
    if (mod && e.key.toLowerCase() === 'a') {
      e.preventDefault();
      if (rows.length && columns.length) setRange({ anchor: { r: 0, c: 0 }, focus: { r: rows.length - 1, c: columns.length - 1 } });
      return;
    }
    if (e.key === 'Escape') {
      setRange(null);
      return;
    }
    if (rows.length === 0 || columns.length === 0) return;
    if (e.key === 'Enter' && range && props.onRowActivate) {
      e.preventDefault();
      props.onRowActivate(rows[Math.min(rows.length - 1, range.focus.r)]);
      return;
    }

    const current = range?.focus ?? { r: 0, c: 0 };
    const page = Math.max(1, Math.floor((viewport.height - HEADER_HEIGHT) / ROW_HEIGHT) - 1);
    let next: CellPos | null = null;
    switch (e.key) {
      case 'ArrowDown':
        next = { r: mod ? rows.length - 1 : current.r + 1, c: current.c };
        break;
      case 'ArrowUp':
        next = { r: mod ? 0 : current.r - 1, c: current.c };
        break;
      case 'ArrowRight':
        next = { r: current.r, c: mod ? columns.length - 1 : current.c + 1 };
        break;
      case 'ArrowLeft':
        next = { r: current.r, c: mod ? 0 : current.c - 1 };
        break;
      case 'PageDown':
        next = { r: current.r + page, c: current.c };
        break;
      case 'PageUp':
        next = { r: current.r - page, c: current.c };
        break;
      case 'Home':
        next = mod ? { r: 0, c: 0 } : { r: current.r, c: 0 };
        break;
      case 'End':
        next = mod ? { r: rows.length - 1, c: columns.length - 1 } : { r: current.r, c: columns.length - 1 };
        break;
      case ' ':
        if (e.shiftKey && range && props.onSelectedRowsChange) {
          e.preventDefault();
          const set = new Set(props.selectedRows);
          const id = rows[current.r];
          if (set.has(id)) set.delete(id);
          else set.add(id);
          props.onSelectedRowsChange(set);
        }
        return;
      default:
        return;
    }
    e.preventDefault();
    next = { r: Math.max(0, Math.min(rows.length - 1, next.r)), c: Math.max(0, Math.min(columns.length - 1, next.c)) };
    setRange(e.shiftKey && range ? { anchor: range.anchor, focus: next } : { anchor: next, focus: next });
    scrollIntoView(next);
    props.onActiveRowChange?.(rows[next.r]);
  };

  const cellFromEvent = (e: Event): CellPos | null => {
    const el = (e.target as HTMLElement).closest<HTMLElement>('[data-c]');
    if (!el) return null;
    return { r: Number(el.dataset.r), c: Number(el.dataset.c) };
  };

  const onCellPointerDown = (e: PointerEvent) => {
    if (e.button !== 0) return;
    const pos = cellFromEvent(e);
    if (!pos) return;
    scrollRef.current?.focus({ preventScroll: true });
    setRange(e.shiftKey && range ? { anchor: range.anchor, focus: pos } : { anchor: pos, focus: pos });
    selectingRef.current = true;
    if (pos.r < rows.length) props.onActiveRowChange?.(rows[pos.r]);
  };

  const onCellDoubleClick = (e: MouseEvent) => {
    const pos = cellFromEvent(e);
    if (pos && pos.r < rows.length) props.onRowActivate?.(rows[pos.r]);
  };

  const onCellPointerOver = (e: PointerEvent) => {
    if (!selectingRef.current || !(e.buttons & 1)) return;
    const pos = cellFromEvent(e);
    if (pos) setRange(r => (r ? { anchor: r.anchor, focus: pos } : r));
  };

  useEffect(() => {
    const stop = () => (selectingRef.current = false);
    window.addEventListener('pointerup', stop);
    return () => window.removeEventListener('pointerup', stop);
  }, []);

  const onRowNumberDown = (e: PointerEvent, index: number) => {
    if (e.button !== 0 || !props.onSelectedRowsChange) return;
    e.stopPropagation();
    const id = rows[index];
    const current = props.selectedRows ?? new Set<number>();
    let next: Set<number>;
    if (e.shiftKey && lastRowClick.current !== null) {
      next = e.ctrlKey || e.metaKey ? new Set(current) : new Set();
      const [a, b] = [Math.min(lastRowClick.current, index), Math.max(lastRowClick.current, index)];
      for (let i = a; i <= b; i++) next.add(rows[i]);
    } else if (e.ctrlKey || e.metaKey) {
      next = new Set(current);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      lastRowClick.current = index;
    } else {
      next = current.size === 1 && current.has(id) ? new Set() : new Set([id]);
      lastRowClick.current = index;
    }
    setRange(null);
    props.onSelectedRowsChange(next);
    props.onActiveRowChange?.(id);
  };

  const toggleAllRows = () => {
    if (!props.onSelectedRowsChange) return;
    const current = props.selectedRows ?? new Set<number>();
    props.onSelectedRowsChange(current.size > 0 ? new Set() : new Set(rows));
  };

  // ------------------------------------------------------------------ header interactions

  const onHeaderPointerDown = (e: PointerEvent, columnId: string) => {
    if (e.button !== 0) return;
    const target = e.target as HTMLElement;
    if (target.closest('.resize-handle, .menu-btn')) return;
    const startX = e.clientX;
    let moved = false;
    let dropTarget: { id: string | null; after: boolean } = { id: null, after: false };
    const header = e.currentTarget as HTMLElement;
    header.setPointerCapture(e.pointerId);

    const move = (ev: PointerEvent) => {
      if (!props.onReorder) return;
      if (!moved && Math.abs(ev.clientX - startX) < 5) return;
      moved = true;
      const under = document.elementFromPoint(ev.clientX, ev.clientY)?.closest<HTMLElement>('.ghead[data-id]');
      if (under && under.dataset.id) {
        const rect = under.getBoundingClientRect();
        dropTarget = { id: under.dataset.id, after: ev.clientX > rect.left + rect.width / 2 };
      }
      setDrag({ id: columnId, target: dropTarget.id, after: dropTarget.after });
    };
    const up = (ev: PointerEvent) => {
      header.removeEventListener('pointermove', move);
      header.removeEventListener('pointerup', up);
      header.removeEventListener('pointercancel', up);
      setDrag(null);
      if (!moved) {
        props.onSort?.(columnId, ev.shiftKey);
        return;
      }
      if (props.onReorder && dropTarget.id && dropTarget.id !== columnId) {
        const rest = columns.map(c => c.id).filter(id => id !== columnId);
        const before = rest[rest.indexOf(dropTarget.id) + (dropTarget.after ? 1 : 0)] ?? null;
        props.onReorder(columnId, before);
      }
    };
    header.addEventListener('pointermove', move);
    header.addEventListener('pointerup', up);
    header.addEventListener('pointercancel', up);
  };

  const onResizeDown = (e: PointerEvent, column: GridColumn, index: number) => {
    e.preventDefault();
    e.stopPropagation();
    const handle = e.currentTarget as HTMLElement;
    handle.setPointerCapture(e.pointerId);
    handle.classList.add('active');
    const startX = e.clientX;
    const startWidth = widths[index];
    let width = startWidth;
    const move = (ev: PointerEvent) => {
      width = Math.max(MIN_WIDTH, Math.round(startWidth + ev.clientX - startX));
      setLiveWidths(w => ({ ...w, [column.id]: width }));
    };
    const up = () => {
      handle.classList.remove('active');
      handle.removeEventListener('pointermove', move);
      handle.removeEventListener('pointerup', up);
      setLiveWidths(w => {
        const { [column.id]: _, ...rest } = w;
        return rest;
      });
      if (width !== startWidth) props.onResize?.(column.id, width);
    };
    handle.addEventListener('pointermove', move);
    handle.addEventListener('pointerup', up);
  };

  const autoSize = (column: GridColumn) => {
    const source = columnById.get(column.id);
    if (!source) return;
    let longest = column.name.length + 4;
    for (let i = firstRow; i < lastRow; i++) longest = Math.max(longest, source.raw[rows[i]]?.length ?? 0);
    props.onResize?.(column.id, Math.round(Math.max(MIN_WIDTH, Math.min(600, longest * 7.4 + 26))));
  };

  // ------------------------------------------------------------------ render

  const pinnedLeft = (i: number) => starts[i];
  const cellStyle = (i: number) =>
    i < pinnedCount ? { width: widths[i], left: pinnedLeft(i) } : { width: widths[i] };

  const headerCells = renderedCols.map((ci, k) => {
    const column = columns[ci];
    const sorted = sortIndex.get(column.id);
    const isPinned = ci < pinnedCount;
    const dropClass =
      drag && drag.target === column.id && drag.id !== column.id ? (drag.after ? 'drop-after' : 'drop-before') : null;
    return [
      k === pinnedCount && leadingSpace > 0 ? <div key="lead" style={{ width: leadingSpace, flex: 'none' }} /> : null,
      <div
        key={column.id}
        role="columnheader"
        aria-colindex={ci + 2}
        aria-sort={sorted ? (sorted.direction === 'asc' ? 'ascending' : 'descending') : 'none'}
        data-id={column.id}
        class={cx('ghead', isPinned && 'pinned', isPinned && ci === pinnedCount - 1 && 'pinned-last', drag?.id === column.id && 'dragging', dropClass)}
        style={{ ...cellStyle(ci), height: HEADER_HEIGHT }}
        title={`${column.name} (${TYPE_LABELS[column.type]}). Click to sort, Shift+click to add to the sort, drag to move.`}
        onPointerDown={e => onHeaderPointerDown(e, column.id)}
        onContextMenu={e => {
          if (!props.onColumnMenu) return;
          e.preventDefault();
          props.onColumnMenu(column.id, { x: e.clientX, y: e.clientY });
        }}
      >
        <span class={`badge ${column.type}`} aria-hidden="true">
          {TYPE_BADGES[column.type]}
        </span>
        <span class="title">{column.name}</span>
        {sorted && (
          <span class="sort-ind" aria-hidden="true">
            <Icon name={sorted.direction === 'asc' ? 'arrowUp' : 'arrowDown'} size={12} />
            {(props.sort?.length ?? 0) > 1 ? sorted.order : ''}
          </span>
        )}
        {props.onColumnMenu && (
          <button
            class="icon-btn menu-btn"
            aria-label={`Options for ${column.name}`}
            onClick={e => {
              const rect = (e.currentTarget as HTMLElement).getBoundingClientRect();
              props.onColumnMenu!(column.id, { x: rect.left, y: rect.bottom + 2 });
            }}
          >
            <Icon name="chevronDown" size={14} />
          </button>
        )}
        {props.onResize && (
          <div
            class="resize-handle"
            role="separator"
            aria-orientation="vertical"
            aria-label={`Resize ${column.name}`}
            onPointerDown={e => onResizeDown(e, column, ci)}
            onDblClick={() => autoSize(column)}
          />
        )}
      </div>,
    ];
  });

  const bodyRows = [];
  for (let r = firstRow; r < lastRow; r++) {
    const rowId = rows[r];
    const selectedRow = props.selectedRows?.has(rowId) ?? false;
    const cells = renderedCols.map((ci, k) => {
      const column = columns[ci];
      const source = columnById.get(column.id)!;
      const raw = source.raw[rowId];
      const isNull = source.nulls[rowId] === 1;
      const invalid = !isNull && source.num !== null && Number.isNaN(source.num[rowId]);
      const isPinned = ci < pinnedCount;
      const selected = inRange(r, ci);
      const focused = range && range.focus.r === r && range.focus.c === ci;
      return [
        k === pinnedCount && leadingSpace > 0 ? <div key="lead" style={{ width: leadingSpace, flex: 'none' }} /> : null,
        <div
          key={column.id}
          role="gridcell"
          aria-colindex={ci + 2}
          aria-selected={selected}
          data-r={r}
          data-c={ci}
          class={cx(
            'gcell',
            column.type === 'number' && !invalid && 'num',
            isNull && 'null',
            invalid && 'invalid',
            isPinned && 'pinned',
            isPinned && ci === pinnedCount - 1 && 'pinned-last',
            selected && 'sel',
            focused && 'focus',
          )}
          style={{ ...cellStyle(ci), height: ROW_HEIGHT, lineHeight: `${ROW_HEIGHT - 1}px` }}
          title={invalid ? `Not a valid ${TYPE_LABELS[column.type].toLowerCase()}: ${raw}` : raw.length > 40 ? raw.slice(0, 1000) : undefined}
        >
          {raw}
        </div>,
      ];
    });
    bodyRows.push(
      <div
        key={rowId}
        role="row"
        aria-rowindex={r + 2}
        aria-selected={selectedRow}
        class={cx('grid-row', r % 2 === 1 && 'alt', selectedRow && 'row-selected', props.activeRow === rowId && 'row-active')}
        style={{ top: r * ROW_HEIGHT, width: totalWidth, height: ROW_HEIGHT }}
      >
        <div
          class="gcell rownum"
          role="rowheader"
          style={{ width: rowNumberWidth, height: ROW_HEIGHT, lineHeight: `${ROW_HEIGHT - 1}px` }}
          onPointerDown={e => onRowNumberDown(e, r)}
          title="Click to select the row; Ctrl/⌘+click or Shift+click to select several"
        >
          {props.rowNumbers === 'position' ? r + 1 : rowId + 1}
        </div>
        {cells}
      </div>,
    );
  }

  const selectedCount = props.selectedRows?.size ?? 0;

  return (
    <div
      ref={scrollRef}
      class="grid"
      role="grid"
      aria-label={props.ariaLabel}
      aria-rowcount={rows.length + 1}
      aria-colcount={columns.length + 1}
      aria-multiselectable="true"
      tabIndex={0}
      onScroll={onScroll}
      onKeyDown={onKeyDown}
    >
      <div class="grid-header" role="row" aria-rowindex={1} style={{ width: totalWidth, height: HEADER_HEIGHT }}>
        <div class="ghead rownum" style={{ width: rowNumberWidth, height: HEADER_HEIGHT }} role="columnheader" aria-colindex={1}>
          {props.onSelectedRowsChange && (
            <input
              type="checkbox"
              aria-label={selectedCount ? 'Clear row selection' : 'Select all rows'}
              checked={selectedCount > 0 && selectedCount >= rows.length}
              indeterminate={selectedCount > 0 && selectedCount < rows.length}
              onChange={toggleAllRows}
            />
          )}
        </div>
        {headerCells}
      </div>
      <div
        class="grid-body"
        style={{ height: Math.max(bodyHeight, 1), width: totalWidth }}
        onPointerDown={onCellPointerDown}
        onPointerOver={onCellPointerOver}
        onDblClick={onCellDoubleClick}
      >
        {bodyRows}
      </div>
      {rows.length === 0 && <div class="grid-empty">{props.emptyMessage ?? 'No rows to show.'}</div>}
    </div>
  );
}
