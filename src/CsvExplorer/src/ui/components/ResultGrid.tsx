import { useEffect, useMemo, useState } from 'preact/hooks';
import { allRows } from '../../core/dataset';
import { sortRows, toggleSort } from '../../core/sort';
import type { Dataset, SortSpec } from '../../core/types';
import { DataGrid, defaultColumnWidth, type GridColumn } from './DataGrid';

/**
 * Grid for derived results (group by, SQL). Keeps its own sort and column widths
 * and reports the rows in display order, so exports match what is shown.
 */
export function ResultGrid(props: {
  dataset: Dataset;
  ariaLabel: string;
  onRowsChange?: (rows: Uint32Array) => void;
  emptyMessage?: string;
}) {
  const { dataset } = props;
  const [sort, setSort] = useState<SortSpec[]>([]);
  const [widths, setWidths] = useState<Record<string, number>>({});

  useEffect(() => {
    setSort([]);
    setWidths({});
  }, [dataset]);

  const rows = useMemo(() => {
    const all = allRows(dataset.rowCount);
    return sort.length ? sortRows(dataset, all, sort) : all;
  }, [dataset, sort]);

  useEffect(() => props.onRowsChange?.(rows), [rows]);

  const columns: GridColumn[] = useMemo(
    () =>
      dataset.columns.map(c => ({
        id: c.id,
        name: c.name,
        type: c.type,
        width: widths[c.id] ?? defaultColumnWidth(c),
        pinned: false,
      })),
    [dataset, widths],
  );

  return (
    <DataGrid
      dataset={dataset}
      columns={columns}
      rows={rows}
      ariaLabel={props.ariaLabel}
      sort={sort}
      onSort={(id, additive) => setSort(s => toggleSort(s, id, additive))}
      onResize={(id, w) => setWidths(ws => ({ ...ws, [id]: w }))}
      rowNumbers="position"
      emptyMessage={props.emptyMessage}
    />
  );
}
