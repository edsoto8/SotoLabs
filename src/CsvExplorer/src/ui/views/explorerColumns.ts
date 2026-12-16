import type { AppState } from '../../state/app';
import { defaultColumnWidth, type GridColumn } from '../components/DataGrid';
import type { Column } from '../../core/types';

const widthCache = new WeakMap<Column, number>();

function widthOf(column: Column, layoutWidths: Record<string, number>): number {
  const set = layoutWidths[column.id];
  if (set) return set;
  let w = widthCache.get(column);
  if (w === undefined) {
    w = defaultColumnWidth(column);
    widthCache.set(column, w);
  }
  return w;
}

/** Column ids in grid order: pinned columns first, then the user's order. */
export function orderedColumnIds(state: Pick<AppState, 'dataset' | 'layout'>, visibleOnly: boolean): string[] {
  const { dataset, layout } = state;
  if (!dataset) return [];
  const present = new Set(dataset.columns.map(c => c.id));
  const order = layout.order.length ? layout.order.filter(id => present.has(id)) : dataset.columns.map(c => c.id);
  const hidden = new Set(layout.hidden);
  const pinned = new Set(layout.pinned);
  const ids = visibleOnly ? order.filter(id => !hidden.has(id)) : order;
  return [...ids.filter(id => pinned.has(id)), ...ids.filter(id => !pinned.has(id))];
}

export function gridColumns(state: Pick<AppState, 'dataset' | 'layout'>): GridColumn[] {
  const { dataset, layout } = state;
  if (!dataset) return [];
  const byId = new Map(dataset.columns.map(c => [c.id, c]));
  const pinned = new Set(layout.pinned);
  return orderedColumnIds(state, true).map(id => {
    const column = byId.get(id)!;
    return { id, name: column.name, type: column.type, width: widthOf(column, layout.widths), pinned: pinned.has(id) };
  });
}
