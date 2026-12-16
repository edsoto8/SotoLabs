import { applyFilters, EMPTY_FILTERS, type FilterCondition, type FilterModel } from '../core/filter';
import { sortRows } from '../core/sort';
import { applyStep, describeStep, type TransformStep } from '../core/transform';
import { countDuplicateRows, countMissing, rowKey } from '../core/dataset';
import type { Delimiter, ParseOptions } from '../core/parser';
import type { Dataset, SortSpec } from '../core/types';
import { CancelledError, startParse, type ParseJob } from '../workers/parseClient';
import { createStore } from './store';

/**
 * Application state manager. Holds the imported dataset (never modified), the
 * transformation history, and the explorer's filters, sort and layout, and keeps
 * the derived view (filtered + sorted rows) up to date.
 */

export type TabId = 'explorer' | 'profile' | 'groupby' | 'pivot' | 'charts' | 'sql' | 'transform';

export const TABS: { id: TabId; label: string; shortcut: string }[] = [
  { id: 'explorer', label: 'Data Explorer', shortcut: 'Alt+1' },
  { id: 'profile', label: 'Column Profile', shortcut: 'Alt+2' },
  { id: 'groupby', label: 'Group By', shortcut: 'Alt+3' },
  { id: 'pivot', label: 'Pivot Table', shortcut: 'Alt+4' },
  { id: 'charts', label: 'Visualizations', shortcut: 'Alt+5' },
  { id: 'sql', label: 'SQL Workspace', shortcut: 'Alt+6' },
  { id: 'transform', label: 'Transformations', shortcut: 'Alt+7' },
];

export type ThemeSetting = 'system' | 'light' | 'dark';
export type DialogId = 'import' | 'export' | 'settings' | 'shortcuts' | null;

export interface ImportInfo {
  name: string;
  source: 'paste' | 'file' | 'sample';
  sizeBytes: number;
  encoding: string;
  delimiter: Delimiter;
  hasHeader: boolean;
  options: ParseOptions;
  warnings: string[];
  malformedRows: number;
  parseMs: number;
}

/** Where the current data came from, kept so it can be re-imported with different options. */
export type ImportSource = { text: string } | { file: File };

export interface ColumnLayout {
  order: string[];
  hidden: string[];
  pinned: string[];
  widths: Record<string, number>;
}

export interface Toast {
  id: number;
  kind: 'info' | 'success' | 'error';
  message: string;
}

export interface AppState {
  original: Dataset | null;
  importInfo: ImportInfo | null;
  /** Applied transformation steps and the dataset after each (index 0 = original). */
  steps: TransformStep[];
  stepLabels: string[];
  stepResults: Dataset[];
  redoSteps: TransformStep[];
  /** Current (transformed) dataset. */
  dataset: Dataset | null;
  /** Increments whenever `dataset` changes. */
  version: number;

  filters: FilterModel;
  search: string;
  sort: SortSpec[];
  layout: ColumnLayout;
  /** Rows passing filters + search, in original order. */
  filtered: Uint32Array;
  /** `filtered`, sorted. This is what the grid shows. */
  view: Uint32Array;
  /** Selected rows (indices into `dataset`). */
  selectedRows: ReadonlySet<number>;
  missingValues: number;
  duplicateRows: number | null;

  activeTab: TabId;
  sidePanelOpen: boolean;
  theme: ThemeSetting;
  pageSize: number;
  page: number;
  safeExport: boolean;
  /** Show the record (card) panel beside the data grid. */
  recordView: boolean;
  dialog: DialogId;
  busy: { label: string; cancel?: () => void } | null;
  lastOperation: { label: string; ms: number } | null;
  toasts: Toast[];
}

function loadPreference<T>(key: string, fallback: T): T {
  try {
    const value = localStorage.getItem(`sotolabs.csvExplorer.${key}`);
    return value === null ? fallback : (JSON.parse(value) as T);
  } catch {
    return fallback;
  }
}

/** Only UI preferences are saved; dataset contents are never persisted. */
export function savePreference(key: string, value: unknown) {
  try {
    localStorage.setItem(`sotolabs.csvExplorer.${key}`, JSON.stringify(value));
  } catch {
    // Storage can be unavailable (private mode, iframes); preferences are optional.
  }
}

const EMPTY_ROWS = new Uint32Array(0);

export const store = createStore<AppState>({
  original: null,
  importInfo: null,
  steps: [],
  stepLabels: [],
  stepResults: [],
  redoSteps: [],
  dataset: null,
  version: 0,
  filters: EMPTY_FILTERS,
  search: '',
  sort: [],
  layout: { order: [], hidden: [], pinned: [], widths: {} },
  filtered: EMPTY_ROWS,
  view: EMPTY_ROWS,
  selectedRows: new Set(),
  missingValues: 0,
  duplicateRows: null,
  activeTab: 'explorer',
  sidePanelOpen: loadPreference('sidePanelOpen', true),
  theme: loadPreference<ThemeSetting>('theme', 'system'),
  pageSize: loadPreference('pageSize', 0),
  page: 0,
  safeExport: loadPreference('safeExport', true),
  recordView: loadPreference('recordView', false),
  dialog: null,
  busy: null,
  lastOperation: null,
  toasts: [],
});

export const getState = store.get;

// ---------------------------------------------------------------------------
// Notifications and busy state
// ---------------------------------------------------------------------------

let toastId = 0;

export function notify(message: string, kind: Toast['kind'] = 'info') {
  const id = ++toastId;
  store.set(s => ({ toasts: [...s.toasts.slice(-3), { id, kind, message }] }));
  setTimeout(() => dismissToast(id), kind === 'error' ? 8000 : 4000);
}

export function dismissToast(id: number) {
  store.set(s => ({ toasts: s.toasts.filter(t => t.id !== id) }));
}

/** Lets the browser paint (e.g. a loading indicator) before a long synchronous task. */
export const nextPaint = () => new Promise<void>(resolve => requestAnimationFrame(() => setTimeout(resolve, 0)));

/** Runs an expensive operation with a busy indicator and records how long it took. */
export async function runBusy<T>(label: string, task: () => T | Promise<T>, record = true): Promise<T> {
  store.set({ busy: { label } });
  await nextPaint();
  const started = performance.now();
  try {
    return await task();
  } finally {
    const ms = performance.now() - started;
    store.set(record ? { busy: null, lastOperation: { label, ms } } : { busy: null });
  }
}

// ---------------------------------------------------------------------------
// Derived view
// ---------------------------------------------------------------------------

function visibleColumnIds(state: Pick<AppState, 'dataset' | 'layout'>): string[] {
  if (!state.dataset) return [];
  const hidden = new Set(state.layout.hidden);
  return state.dataset.columns.filter(c => !hidden.has(c.id)).map(c => c.id);
}

function computeView(state: AppState): Pick<AppState, 'filtered' | 'view'> {
  const { dataset } = state;
  if (!dataset) return { filtered: EMPTY_ROWS, view: EMPTY_ROWS };
  const filtered = applyFilters(dataset, state.filters, {
    search: state.search,
    searchColumnIds: visibleColumnIds(state),
  });
  const view = state.sort.length ? sortRows(dataset, filtered, state.sort) : filtered;
  return { filtered, view };
}

let viewToken = 0;

/** Recomputes filtered/sorted rows after filters, search or sort changed. */
export async function refreshView(label = 'Filter and sort') {
  const token = ++viewToken;
  const state = store.get();
  const big = (state.dataset?.rowCount ?? 0) > 50_000;
  const run = () => {
    if (token !== viewToken) return; // superseded by a newer change
    const started = performance.now();
    const result = computeView(store.get());
    store.set({ ...result, page: 0, lastOperation: { label, ms: performance.now() - started } });
  };
  if (big) {
    store.set({ busy: { label: `${label}…` } });
    await nextPaint();
    try {
      run();
    } finally {
      if (token === viewToken) store.set({ busy: null });
    }
  } else run();
}

let searchTimer: ReturnType<typeof setTimeout> | undefined;

export function setSearch(search: string) {
  store.set({ search });
  clearTimeout(searchTimer);
  searchTimer = setTimeout(() => void refreshView('Search'), 200);
}

export function setFilters(filters: FilterModel) {
  store.set({ filters });
  void refreshView('Filter');
}

export function addFilter(condition: FilterCondition) {
  const { filters } = store.get();
  setFilters({ ...filters, conditions: [...filters.conditions, condition] });
}

export function updateFilter(condition: FilterCondition) {
  const { filters } = store.get();
  setFilters({ ...filters, conditions: filters.conditions.map(c => (c.id === condition.id ? condition : c)) });
}

export function removeFilter(id: string) {
  const { filters } = store.get();
  setFilters({ ...filters, conditions: filters.conditions.filter(c => c.id !== id) });
}

export function clearFilters() {
  store.set({ search: '' });
  setFilters({ ...store.get().filters, conditions: [] });
}

export function setSort(sort: SortSpec[]) {
  store.set({ sort });
  void refreshView('Sort');
}

export function setSelectedRows(selectedRows: ReadonlySet<number>) {
  store.set({ selectedRows });
}

// ---------------------------------------------------------------------------
// Column layout
// ---------------------------------------------------------------------------

/** Keeps the user's column order for existing columns and slots new ones in next to their neighbours. */
function mergeOrder(previous: string[], dataset: Dataset): string[] {
  const ids = dataset.columns.map(c => c.id);
  const present = new Set(ids);
  const order = previous.filter(id => present.has(id));
  const placed = new Set(order);
  ids.forEach((id, i) => {
    if (placed.has(id)) return;
    const before = i > 0 ? order.indexOf(ids[i - 1]) : -1;
    order.splice(before + 1, 0, id);
    placed.add(id);
  });
  return order;
}

export function setLayout(patch: Partial<ColumnLayout>) {
  const layout = { ...store.get().layout, ...patch };
  const searchColumnsChanged = patch.hidden !== undefined;
  store.set({ layout });
  if (searchColumnsChanged && store.get().search) void refreshView('Search');
}

export function toggleHidden(columnId: string) {
  const { hidden } = store.get().layout;
  setLayout({ hidden: hidden.includes(columnId) ? hidden.filter(id => id !== columnId) : [...hidden, columnId] });
}

export function togglePinned(columnId: string) {
  const { pinned } = store.get().layout;
  setLayout({ pinned: pinned.includes(columnId) ? pinned.filter(id => id !== columnId) : [...pinned, columnId] });
}

export function moveColumn(columnId: string, toIndex: number) {
  const order = store.get().layout.order.filter(id => id !== columnId);
  order.splice(Math.max(0, Math.min(order.length, toIndex)), 0, columnId);
  setLayout({ order });
}

// ---------------------------------------------------------------------------
// Dataset changes
// ---------------------------------------------------------------------------

/** Updates everything that depends on the current dataset. */
function datasetChanged(dataset: Dataset | null, extra: Partial<AppState> = {}) {
  const state = store.get();
  const ids = new Set(dataset?.columns.map(c => c.id) ?? []);
  const keep = (id: string) => ids.has(id);
  const layout: ColumnLayout = dataset
    ? {
        order: mergeOrder(state.layout.order, dataset),
        hidden: state.layout.hidden.filter(keep),
        pinned: state.layout.pinned.filter(keep),
        widths: Object.fromEntries(Object.entries(state.layout.widths).filter(([id]) => keep(id))),
      }
    : { order: [], hidden: [], pinned: [], widths: {} };

  store.set({
    dataset,
    version: state.version + 1,
    layout,
    filters: { ...state.filters, conditions: state.filters.conditions.filter(c => keep(c.columnId)) },
    sort: state.sort.filter(s => keep(s.columnId)),
    selectedRows: new Set(),
    missingValues: dataset ? countMissing(dataset) : 0,
    duplicateRows: null,
    page: 0,
    ...extra,
  });
  const next = store.get();
  store.set(computeView(next));
  scheduleDuplicateCount();
}

let duplicateTimer: ReturnType<typeof setTimeout> | undefined;
const DUPLICATE_CHUNK = 25_000;

/**
 * Duplicate detection builds a key for every row, which takes about a second at
 * 500k rows. It runs in small chunks between frames after the UI has updated,
 * and stops as soon as the dataset changes again.
 */
function scheduleDuplicateCount() {
  clearTimeout(duplicateTimer);
  const { dataset, version } = store.get();
  if (!dataset) return;
  if (dataset.rowCount <= DUPLICATE_CHUNK) {
    duplicateTimer = setTimeout(() => {
      if (store.get().version === version) store.set({ duplicateRows: countDuplicateRows(dataset) });
    }, 50);
    return;
  }
  const seen = new Set<string>();
  let duplicates = 0;
  let next = 0;
  const step = () => {
    if (store.get().version !== version) return;
    const end = Math.min(dataset.rowCount, next + DUPLICATE_CHUNK);
    for (let r = next; r < end; r++) {
      const key = rowKey(dataset.columns, r);
      if (seen.has(key)) duplicates++;
      else seen.add(key);
    }
    next = end;
    if (next < dataset.rowCount) duplicateTimer = setTimeout(step, 0);
    else store.set({ duplicateRows: duplicates });
  };
  duplicateTimer = setTimeout(step, 50);
}

// ---------------------------------------------------------------------------
// Import
// ---------------------------------------------------------------------------

let lastSource: ImportSource | null = null;
let currentJob: ParseJob | null = null;

export function getLastSource() {
  return lastSource;
}

export async function importData(
  input: ImportSource,
  options: ParseOptions,
  meta: { name: string; source: ImportInfo['source'] },
): Promise<boolean> {
  currentJob?.cancel();
  const job = startParse('text' in input ? { text: input.text } : { file: input.file }, { ...options, name: meta.name }, label =>
    store.set({ busy: { label, cancel: () => job.cancel() } }),
  );
  currentJob = job;
  store.set({ busy: { label: 'Starting parser…', cancel: () => job.cancel() } });

  try {
    const result = await job.promise;
    const dataset = { ...result.dataset, name: meta.name };
    lastSource = input;
    // A new import starts with a clean workspace.
    store.set({ filters: EMPTY_FILTERS, search: '', sort: [], layout: { order: [], hidden: [], pinned: [], widths: {} } });
    datasetChanged(dataset, {
      original: dataset,
      importInfo: {
        name: meta.name,
        source: meta.source,
        sizeBytes: result.sizeBytes,
        encoding: result.encoding,
        delimiter: result.delimiter,
        hasHeader: result.hasHeader,
        options,
        warnings: result.warnings,
        malformedRows: result.malformedRows,
        parseMs: result.parseMs,
      },
      steps: [],
      stepLabels: [],
      stepResults: [dataset],
      redoSteps: [],
      busy: null,
      lastOperation: { label: 'Import', ms: result.parseMs },
      dialog: null,
    });
    if (dataset.rowCount === 0 && dataset.columns.length === 0) notify('No data was found in the input.', 'error');
    else if (result.malformedRows > 0) {
      notify(`${result.malformedRows.toLocaleString('en-US')} rows had an unexpected number of fields. See Import details.`, 'info');
    }
    return true;
  } catch (error) {
    // A newer import replaced this one: it owns the busy state and messages now.
    if (currentJob !== job) return false;
    store.set({ busy: null });
    if (!(error instanceof CancelledError)) {
      notify(`Could not read the data: ${error instanceof Error ? error.message : String(error)}`, 'error');
    } else notify('Import cancelled.');
    return false;
  } finally {
    if (currentJob === job) currentJob = null;
  }
}

/** Clears the workspace ("New dataset"). */
export function newDataset() {
  lastSource = null;
  store.set({ filters: EMPTY_FILTERS, search: '', sort: [] });
  datasetChanged(null, {
    original: null,
    importInfo: null,
    steps: [],
    stepLabels: [],
    stepResults: [],
    redoSteps: [],
    lastOperation: null,
  });
}

// ---------------------------------------------------------------------------
// Transformations (undo / redo / reset)
// ---------------------------------------------------------------------------

export async function applyTransform(step: TransformStep): Promise<boolean> {
  const state = store.get();
  if (!state.dataset) return false;
  try {
    const before = state.dataset;
    const label = describeStep(step, before);
    const after = await runBusy(label, () => applyStep(before, step));
    datasetChanged(after, {
      steps: [...state.steps, step],
      stepLabels: [...state.stepLabels, label],
      stepResults: [...state.stepResults, after],
      redoSteps: [],
    });
    notify(`${label} — ${after.rowCount.toLocaleString('en-US')} rows, ${after.columns.length} columns.`, 'success');
    return true;
  } catch (error) {
    notify(error instanceof Error ? error.message : String(error), 'error');
    return false;
  }
}

export function undo() {
  const state = store.get();
  if (state.steps.length === 0) return;
  const step = state.steps[state.steps.length - 1];
  const results = state.stepResults.slice(0, -1);
  datasetChanged(results[results.length - 1], {
    steps: state.steps.slice(0, -1),
    stepLabels: state.stepLabels.slice(0, -1),
    stepResults: results,
    redoSteps: [...state.redoSteps, step],
  });
  notify(`Undid: ${state.stepLabels[state.stepLabels.length - 1]}`);
}

export async function redo() {
  const state = store.get();
  const step = state.redoSteps[state.redoSteps.length - 1];
  if (!step || !state.dataset) return;
  const redoSteps = state.redoSteps.slice(0, -1);
  const ok = await applyTransform(step);
  if (ok) store.set({ redoSteps });
}

export function resetTransforms() {
  const state = store.get();
  if (!state.original || state.steps.length === 0) return;
  datasetChanged(state.original, {
    steps: [],
    stepLabels: [],
    stepResults: [state.original],
    redoSteps: [],
  });
  notify('All transformations were removed. Showing the original data.');
}

// ---------------------------------------------------------------------------
// UI preferences
// ---------------------------------------------------------------------------

export function setTab(activeTab: TabId) {
  store.set({ activeTab });
}

export function setTheme(theme: ThemeSetting) {
  store.set({ theme });
  savePreference('theme', theme);
}

export function toggleSidePanel(open?: boolean) {
  const sidePanelOpen = open ?? !store.get().sidePanelOpen;
  store.set({ sidePanelOpen });
  savePreference('sidePanelOpen', sidePanelOpen);
}

export function setPageSize(pageSize: number) {
  store.set({ pageSize, page: 0 });
  savePreference('pageSize', pageSize);
}

export function setSafeExport(safeExport: boolean) {
  store.set({ safeExport });
  savePreference('safeExport', safeExport);
}

export function setRecordView(open?: boolean) {
  const recordView = open ?? !store.get().recordView;
  store.set({ recordView });
  savePreference('recordView', recordView);
}

export function openDialog(dialog: DialogId) {
  store.set({ dialog });
}

export { visibleColumnIds };
