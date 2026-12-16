import { Fragment } from 'preact';
import { useEffect, useMemo, useRef, useState } from 'preact/hooks';
import { activeConditions, defaultOperator, describeCondition } from '../../core/filter';
import { toggleSort } from '../../core/sort';
import {
  addFilter,
  clearFilters,
  moveColumn,
  removeFilter,
  setLayout,
  setRecordView,
  setSearch,
  setSelectedRows,
  setSort,
  setTab,
  store,
  toggleHidden,
  togglePinned,
  toggleSidePanel,
} from '../../state/app';
import { useSelector } from '../../state/store';
import { DataGrid } from '../components/DataGrid';
import { Icon } from '../components/Icon';
import { Menu, useMenu } from '../components/Overlay';
import { RecordPanel } from '../components/RecordPanel';
import { PAGE_SIZES } from '../dialogs/OtherDialogs';
import { gridColumns } from './explorerColumns';
import { ColumnsPanel } from './ColumnsPanel';
import { FiltersPanel, newFilterId } from './FiltersPanel';
import { setProfileColumn } from './ProfileView';
import { Workspace } from './Workspace';

/** Browsers cannot scroll elements taller than ~16M px; beyond this, the grid pages. */
const MAX_VIRTUAL_ROWS = 500_000;

export function ExplorerSide() {
  const [tab, setPanelTab] = useState<'filters' | 'columns'>('filters');
  return (
    <>
      <div class="panel-tabs" role="tablist" aria-label="Explorer panel">
        <button role="tab" aria-selected={tab === 'filters'} onClick={() => setPanelTab('filters')}>
          <Icon name="filter" size={14} /> Filters
        </button>
        <button role="tab" aria-selected={tab === 'columns'} onClick={() => setPanelTab('columns')}>
          <Icon name="columns" size={14} /> Columns
        </button>
      </div>
      {tab === 'filters' ? <FiltersPanel /> : <ColumnsPanel />}
    </>
  );
}

export function ExplorerView() {
  const state = useSelector(store, s => s);
  const { dataset, view, sort, layout, filters, search, selectedRows, recordView } = state;
  const menu = useMenu();
  const [menuColumn, setMenuColumn] = useState<string | null>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const [cells, setCells] = useState(0);
  // The current record: shown in the record view and outlined in the grid.
  const [activeRow, setActiveRow] = useState<number | null>(null);
  const [reveal, setReveal] = useState<{ rowId: number; seq: number } | null>(null);
  useEffect(() => {
    if (activeRow !== null && (!dataset || activeRow >= dataset.rowCount)) setActiveRow(null);
  }, [dataset]);

  useEffect(() => {
    const focusSearch = () => searchRef.current?.focus();
    window.addEventListener('csv-explorer:focus-search', focusSearch);
    return () => window.removeEventListener('csv-explorer:focus-search', focusSearch);
  }, []);

  const columns = useMemo(() => gridColumns({ dataset, layout }), [dataset, layout]);

  const pageSize = state.pageSize > 0 ? state.pageSize : view.length > MAX_VIRTUAL_ROWS ? 100_000 : 0;
  const pages = pageSize > 0 ? Math.max(1, Math.ceil(view.length / pageSize)) : 1;
  const page = Math.min(state.page, pages - 1);
  // Memoised so the grid keeps its cell selection between renders.
  const rows = useMemo(
    () => (pageSize > 0 ? view.subarray(page * pageSize, (page + 1) * pageSize) : view),
    [view, page, pageSize],
  );

  if (!dataset) return null;
  const active = activeConditions(dataset, filters);
  const setPage = (p: number) => store.set({ page: Math.max(0, Math.min(pages - 1, p)) });

  /** Makes `rowId` the current record, turning to its page and scrolling the grid to it. */
  const showRecord = (rowId: number, position: number) => {
    setActiveRow(rowId);
    if (pageSize > 0 && Math.floor(position / pageSize) !== page) setPage(Math.floor(position / pageSize));
    setReveal(r => ({ rowId, seq: (r?.seq ?? 0) + 1 }));
  };
  const openRecord = (rowId: number) => {
    setActiveRow(rowId);
    if (!recordView) setRecordView(true);
  };

  const column = menuColumn ? dataset.columns.find(c => c.id === menuColumn) : null;
  const sortDir = sort.find(s => s.columnId === menuColumn)?.direction;

  return (
    <Workspace side={<ExplorerSide />}>
      <div class="explorer-bar">
        <div class="search">
          <Icon name="search" size={14} />
          <input
            ref={searchRef}
            class="input small"
            type="search"
            placeholder="Search all visible columns…"
            value={search}
            onInput={e => setSearch(e.currentTarget.value)}
            aria-label="Search the data"
          />
        </div>
        <div class="chips" aria-label="Active filters">
          {active.map((c, i) => (
            <Fragment key={c.id}>
              {i > 0 && <span class="hint">{filters.logic.toUpperCase()}</span>}
              <span class="chip accent">
                <span title={describeCondition(dataset, c)}>{describeCondition(dataset, c)}</span>
                <button onClick={() => removeFilter(c.id)} aria-label={`Remove filter ${describeCondition(dataset, c)}`}>
                  <Icon name="x" size={12} />
                </button>
              </span>
            </Fragment>
          ))}
          {sort.length > 0 && (
            <span class="chip">
              <span>Sorted by {sort.map(s => `${dataset.columns.find(c => c.id === s.columnId)?.name} ${s.direction === 'asc' ? '↑' : '↓'}`).join(', ')}</span>
              <button onClick={() => setSort([])} aria-label="Clear sort">
                <Icon name="x" size={12} />
              </button>
            </span>
          )}
          {(active.length > 0 || search) && (
            <button class="btn small ghost" onClick={clearFilters}>
              Clear filters
            </button>
          )}
        </div>
        <span style={{ flex: 1 }} />
        <span class="hint" aria-live="polite" data-testid="row-count">
          {view.length.toLocaleString('en-US')} of {dataset.rowCount.toLocaleString('en-US')} rows
          {selectedRows.size > 0 && ` · ${selectedRows.size.toLocaleString('en-US')} selected`}
          {cells > 1 && ` · ${cells.toLocaleString('en-US')} cells`}
        </span>
        {selectedRows.size > 0 && (
          <button class="btn small ghost" onClick={() => setSelectedRows(new Set())}>
            Clear selection
          </button>
        )}
        <button
          class={`btn small${recordView ? ' active' : ' ghost'}`}
          aria-pressed={recordView}
          onClick={() => setRecordView()}
          title="Show the selected row as a card you can scroll through (Enter or double-click a row)"
        >
          <Icon name="card" size={14} /> Record view
        </button>
      </div>

      <div class={`explorer-body${recordView ? ' with-records' : ''}`}>
        <DataGrid
          dataset={dataset}
          columns={columns}
          rows={rows}
          ariaLabel={`${dataset.name} data`}
          sort={sort}
          onSort={(id, additive) => setSort(toggleSort(sort, id, additive))}
          onResize={(id, width) => setLayout({ widths: { ...layout.widths, [id]: width } })}
          onReorder={(id, beforeId) => {
            const order = layout.order.filter(x => x !== id);
            const index = beforeId ? order.indexOf(beforeId) : order.length;
            moveColumn(id, index < 0 ? order.length : index);
          }}
          onColumnMenu={(id, anchor) => {
            setMenuColumn(id);
            menu.openAtPoint(anchor.x, anchor.y);
          }}
          selectedRows={selectedRows}
          onSelectedRowsChange={setSelectedRows}
          onCellSelection={setCells}
          activeRow={recordView ? activeRow : null}
          onActiveRowChange={setActiveRow}
          onRowActivate={openRecord}
          revealRow={reveal}
          emptyMessage={
            dataset.rowCount === 0 ? 'This dataset has no rows.' : 'No rows match the current filters and search.'
          }
        />
        {recordView && (
          <RecordPanel
            dataset={dataset}
            columns={columns}
            view={view}
            activeRow={activeRow}
            onActivate={showRecord}
            selectedRows={selectedRows}
            onSelectedRowsChange={setSelectedRows}
            onClose={() => setRecordView(false)}
          />
        )}
      </div>

      <div class="pager">
        <label class="field-row">
          <span>Rows per page</span>
          <select
            class="select small"
            style={{ width: 'auto' }}
            value={state.pageSize}
            onChange={e => store.set({ pageSize: Number(e.currentTarget.value), page: 0 })}
          >
            {PAGE_SIZES.map(n => (
              <option key={n} value={n}>
                {n === 0 ? 'All (scroll)' : n.toLocaleString('en-US')}
              </option>
            ))}
          </select>
        </label>
        <span class="grow" />
        {pageSize > 0 && (
          <>
            <span>
              Rows {(page * pageSize + 1).toLocaleString('en-US')}–{Math.min(view.length, (page + 1) * pageSize).toLocaleString('en-US')} of{' '}
              {view.length.toLocaleString('en-US')}
            </span>
            <button class="icon-btn" disabled={page === 0} onClick={() => setPage(0)} aria-label="First page">
              <Icon name="chevronsLeft" />
            </button>
            <button class="icon-btn" disabled={page === 0} onClick={() => setPage(page - 1)} aria-label="Previous page">
              <Icon name="chevronLeft" />
            </button>
            <span>
              Page {page + 1} of {pages}
            </span>
            <button class="icon-btn" disabled={page >= pages - 1} onClick={() => setPage(page + 1)} aria-label="Next page">
              <Icon name="chevronRight" />
            </button>
            <button class="icon-btn" disabled={page >= pages - 1} onClick={() => setPage(pages - 1)} aria-label="Last page">
              <Icon name="chevronsRight" />
            </button>
          </>
        )}
      </div>

      {menu.anchor && column && (
        <Menu
          anchor={menu.anchor}
          onClose={menu.close}
          label={`${column.name} options`}
          items={[
            { label: column.name, heading: true },
            { label: 'Sort ascending', icon: 'arrowUp', disabled: sortDir === 'asc', onSelect: () => setSort([{ columnId: column.id, direction: 'asc' }]) },
            { label: 'Sort descending', icon: 'arrowDown', disabled: sortDir === 'desc', onSelect: () => setSort([{ columnId: column.id, direction: 'desc' }]) },
            { label: 'Add to sort', icon: 'plus', disabled: !!sortDir, onSelect: () => setSort([...sort, { columnId: column.id, direction: 'asc' }]) },
            { label: 'Clear sort', icon: 'x', disabled: sort.length === 0, onSelect: () => setSort([]) },
            { label: '', separator: true },
            {
              label: 'Filter this column…',
              icon: 'filter',
              onSelect: () => {
                addFilter({ id: newFilterId(), columnId: column.id, operator: defaultOperator(column.type) });
                toggleSidePanel(true);
              },
            },
            { label: layout.pinned.includes(column.id) ? 'Unpin' : 'Pin to the left', icon: 'pin', onSelect: () => togglePinned(column.id) },
            { label: 'Hide column', icon: 'eyeOff', onSelect: () => toggleHidden(column.id) },
            { label: '', separator: true },
            {
              label: 'Profile this column',
              icon: 'profile',
              onSelect: () => {
                setProfileColumn(column.id);
                setTab('profile');
              },
            },
          ]}
        />
      )}
    </Workspace>
  );
}
