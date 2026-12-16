import type { ComponentType } from 'preact';
import { useEffect, useRef, useState } from 'preact/hooks';
import { DELIMITER_LABELS } from '../core/parser';
import { formatBytes, formatCount, formatDuration } from '../core/format';
import { SAMPLES } from '../samples/samples';
import {
  dismissToast,
  getState,
  newDataset,
  openDialog,
  redo,
  setTab,
  setTheme,
  store,
  TABS,
  toggleSidePanel,
  undo,
  type TabId,
} from '../state/app';
import { useSelector } from '../state/store';
import { Icon, type IconName } from './components/Icon';
import { Spinner } from './components/Overlay';
import { ExportDialog } from './dialogs/ExportDialog';
import { importFile, importPastedText, importSample, ImportDialog, openImport } from './dialogs/ImportDialog';
import { SettingsDialog, ShortcutsDialog } from './dialogs/OtherDialogs';
import { cx, isEditable, modKey } from './util';
import { ExplorerView } from './views/ExplorerView';
import { GroupByView } from './views/GroupByView';
import { PivotView } from './views/PivotView';
import { ProfileView } from './views/ProfileView';
import { TransformView } from './views/TransformView';

/** Application shell: toolbar, summary bar, workspace tabs, status bar, global shortcuts. */

const TAB_ICONS: Record<TabId, IconName> = {
  explorer: 'table',
  profile: 'profile',
  groupby: 'sigma',
  pivot: 'pivot',
  charts: 'chart',
  sql: 'code',
  transform: 'wand',
};

/** Loads a heavy view (Chart.js, SQLite + CodeMirror) only when its tab is first opened. */
function lazyView(load: () => Promise<{ default: ComponentType }>, label: string): ComponentType {
  let loaded: ComponentType | null = null;
  let promise: Promise<void> | null = null;
  return function LazyView() {
    const [, force] = useState(0);
    const [error, setError] = useState<string | null>(null);
    useEffect(() => {
      if (loaded) return;
      promise ??= load().then(m => {
        loaded = m.default;
      });
      promise.then(
        () => force(n => n + 1),
        e => {
          promise = null;
          setError(e instanceof Error ? e.message : String(e));
        },
      );
    }, []);
    if (loaded) {
      const View = loaded;
      return <View />;
    }
    if (error) {
      return (
        <div class="empty-state">
          <Icon name="alert" size={32} />
          <p>
            Could not load the {label}: {error}
          </p>
          <button class="btn" onClick={() => location.reload()}>
            Reload
          </button>
        </div>
      );
    }
    return (
      <div class="empty-state" aria-busy="true">
        <Spinner label={`Loading the ${label}…`} />
      </div>
    );
  };
}

const ChartView = lazyView(() => import('./views/ChartView'), 'chart builder');
const SqlView = lazyView(() => import('./views/SqlView'), 'SQL workspace');

const VIEWS: Record<TabId, ComponentType> = {
  explorer: ExplorerView,
  profile: ProfileView,
  groupby: GroupByView,
  pivot: PivotView,
  charts: ChartView,
  sql: SqlView,
  transform: TransformView,
};

function useTheme() {
  const theme = useSelector(store, s => s.theme);
  useEffect(() => {
    const media = window.matchMedia('(prefers-color-scheme: dark)');
    const apply = () => {
      document.documentElement.dataset.theme = theme === 'system' ? (media.matches ? 'dark' : 'light') : theme;
    };
    apply();
    media.addEventListener('change', apply);
    return () => media.removeEventListener('change', apply);
  }, [theme]);
}

function ToolButton(props: {
  icon: IconName;
  label: string;
  onClick: () => void;
  disabled?: boolean;
  title?: string;
  primary?: boolean;
  collapsible?: boolean;
  iconOnly?: boolean;
  pressed?: boolean;
}) {
  return (
    <button
      class={cx('tbtn', props.primary && 'primary', props.collapsible && 'collapsible', props.iconOnly && 'icon-only')}
      onClick={props.onClick}
      disabled={props.disabled}
      title={props.title ?? props.label}
      aria-label={props.label}
      aria-pressed={props.pressed}
    >
      <Icon name={props.icon} />
      <span class="label">{props.label}</span>
    </button>
  );
}

function Toolbar({ fullscreen, onFullscreen }: { fullscreen: boolean; onFullscreen: () => void }) {
  const hasData = useSelector(store, s => s.dataset !== null);
  const canUndo = useSelector(store, s => s.steps.length > 0);
  const canRedo = useSelector(store, s => s.redoSteps.length > 0);
  const theme = useSelector(store, s => s.theme);
  const dark = theme === 'dark' || (theme === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches);
  const fileInput = useRef<HTMLInputElement>(null);
  return (
    <header class="toolbar">
      <div style={{ display: 'contents' }} role="toolbar" aria-label="CSV Explorer toolbar">
      <a class="brand" href="../../" target="_top" title="Back to SotoLabs">
        <Icon name="database" size={18} /> CSV Explorer <small>SotoLabs</small>
      </a>
      <ToolButton icon="plus" label="New" collapsible onClick={() => (getState().dataset && !confirm('Close the current data? It is not saved anywhere.') ? null : newDataset())} disabled={!hasData} title="Close the current data" />
      <ToolButton icon="upload" label="Import" primary onClick={() => openImport('paste')} title={`Import data (paste, file or sample)`} />
      <ToolButton icon="file" label="Open file" collapsible onClick={() => fileInput.current?.click()} title={`Open a file (${modKey}+O)`} />
      <input
        ref={fileInput}
        type="file"
        accept=".csv,.tsv,.txt,.tab,.psv,.dat,text/csv,text/tab-separated-values,text/plain"
        hidden
        onChange={e => {
          const file = e.currentTarget.files?.[0];
          if (file) importFile(file);
          e.currentTarget.value = '';
        }}
        data-testid="file-input"
      />
      <ToolButton icon="download" label="Export" collapsible onClick={() => openDialog('export')} disabled={!hasData} title={`Export (${modKey}+E)`} />
      <span class="sep" aria-hidden="true" />
      <ToolButton icon="undo" label="Undo" collapsible onClick={undo} disabled={!canUndo} title={`Undo transformation (${modKey}+Z)`} />
      <ToolButton icon="redo" label="Redo" collapsible onClick={() => void redo()} disabled={!canRedo} title={`Redo transformation (${modKey}+Shift+Z)`} />
      <span class="spacer" />
      <ToolButton icon="lock" label="Private: data stays in your browser" iconOnly onClick={() => openDialog('settings')} title="Your data never leaves this browser" />
      <ToolButton
        icon={dark ? 'sun' : 'moon'}
        label={dark ? 'Light mode' : 'Dark mode'}
        iconOnly
        onClick={() => {
          setTheme(dark ? 'light' : 'dark');
        }}
      />
      <ToolButton icon={fullscreen ? 'minimize' : 'maximize'} label={fullscreen ? 'Exit full screen' : 'Full screen'} iconOnly onClick={onFullscreen} pressed={fullscreen} />
      <ToolButton icon="keyboard" label="Keyboard shortcuts" iconOnly onClick={() => openDialog('shortcuts')} title="Keyboard shortcuts (?)" />
      <ToolButton icon="settings" label="Settings" iconOnly onClick={() => openDialog('settings')} />
      </div>
    </header>
  );
}

function Metric({ label, value, sub, warn }: { label: string; value: string; sub?: string; warn?: boolean }) {
  return (
    <div class="metric">
      <span class="metric-label">{label}</span>
      <span class={cx('metric-value', warn && 'warn')}>{value}</span>
      {sub && <span class="metric-sub">{sub}</span>}
    </div>
  );
}

function SummaryBar() {
  const dataset = useSelector(store, s => s.dataset)!;
  const filtered = useSelector(store, s => s.filtered.length);
  const selected = useSelector(store, s => s.selectedRows.size);
  const missing = useSelector(store, s => s.missingValues);
  const duplicates = useSelector(store, s => s.duplicateRows);
  const info = useSelector(store, s => s.importInfo);
  const cells = dataset.rowCount * dataset.columns.length;
  const numeric = dataset.columns.filter(c => c.type === 'number').length;
  return (
    <section class="summary-bar" aria-label="Dataset summary">
      <Metric label="Rows" value={formatCount(dataset.rowCount)} />
      <Metric label="Columns" value={formatCount(dataset.columns.length)} sub={`${numeric} numeric`} />
      <Metric label="Filtered" value={formatCount(filtered)} sub={filtered === dataset.rowCount ? 'no filters' : `${((filtered / Math.max(1, dataset.rowCount)) * 100).toFixed(1)}%`} />
      <Metric label="Selected" value={formatCount(selected)} />
      <Metric label="Missing" value={formatCount(missing)} sub={cells ? `${((missing / cells) * 100).toFixed(1)}% of cells` : undefined} warn={missing > 0} />
      <Metric label="Duplicates" value={duplicates === null ? '…' : formatCount(duplicates)} warn={!!duplicates} />
      {info && <Metric label="Source" value={formatBytes(info.sizeBytes)} sub={`${DELIMITER_LABELS[info.delimiter]} · ${info.encoding}`} />}
    </section>
  );
}

function Tabs() {
  const active = useSelector(store, s => s.activeTab);
  const sideOpen = useSelector(store, s => s.sidePanelOpen);
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
    const i = TABS.findIndex(t => t.id === active);
    const next = TABS[(i + (e.key === 'ArrowRight' ? 1 : TABS.length - 1)) % TABS.length];
    setTab(next.id);
    requestAnimationFrame(() => document.getElementById(`tab-${next.id}`)?.focus());
  };
  return (
    <nav class="tabs" role="tablist" aria-label="Workspaces" onKeyDown={onKeyDown}>
      {TABS.map(t => (
        <button
          key={t.id}
          id={`tab-${t.id}`}
          class="tab"
          role="tab"
          aria-selected={active === t.id}
          aria-controls="workspace-panel"
          tabIndex={active === t.id ? 0 : -1}
          title={`${t.label} (${t.shortcut})`}
          onClick={() => setTab(t.id)}
        >
          <Icon name={TAB_ICONS[t.id]} /> {t.label}
        </button>
      ))}
      <button class="tab side-toggle" onClick={() => toggleSidePanel()} aria-pressed={sideOpen} title={`Show or hide the side panel (${modKey}+B)`}>
        <Icon name="panel" /> {sideOpen ? 'Hide panel' : 'Show panel'}
      </button>
    </nav>
  );
}

function StatusBar() {
  const dataset = useSelector(store, s => s.dataset);
  const info = useSelector(store, s => s.importInfo);
  const busy = useSelector(store, s => s.busy);
  const last = useSelector(store, s => s.lastOperation);
  const filterCount = useSelector(store, s => s.filters.conditions.length + (s.search ? 1 : 0));
  const steps = useSelector(store, s => s.steps.length);
  return (
    <footer class="status-bar" role="contentinfo">
      <span class="grow" title={dataset?.name}>
        {dataset ? (
          <>
            <Icon name="file" size={12} /> {dataset.name} · {formatCount(dataset.rowCount)} × {dataset.columns.length}
            {steps > 0 && ` · ${steps} transformation${steps === 1 ? '' : 's'}`}
          </>
        ) : (
          'No data loaded'
        )}
      </span>
      {busy ? (
        <span class="busy" role="status">
          <span class="spinner" aria-hidden="true" /> {busy.label}
        </span>
      ) : (
        last && (
          <span>
            {last.label}: {formatDuration(last.ms)}
          </span>
        )
      )}
      {dataset && <span>{filterCount ? `${filterCount} active filter${filterCount === 1 ? '' : 's'}` : 'No filters'}</span>}
      {info && info.malformedRows > 0 && (
        <button class="btn ghost small" style={{ padding: '0 6px' }} onClick={() => openImport('paste', true)}>
          <Icon name="alert" size={12} /> {formatCount(info.malformedRows)} malformed rows
        </button>
      )}
      <span>
        <Icon name="lock" size={12} /> Local only
      </span>
    </footer>
  );
}

function EmptyState() {
  const [text, setText] = useState('');
  const fileInput = useRef<HTMLInputElement>(null);
  return (
    <div class="main-scroll" style={{ height: '100%' }}>
      <div class="empty-state">
        <Icon name="database" size={40} />
        <h1>Explore a CSV file</h1>
        <p>
          Paste data, open a file or drop it anywhere on this page. Delimiters, headers and column types are detected automatically. Then filter, profile,
          chart, pivot, query with SQL and clean it up.
        </p>
        <div class="drop-zone">
          <label class="field-label" for="paste-input">
            Paste CSV or TSV data
          </label>
          <textarea
            id="paste-input"
            class="input"
            placeholder={'name,city,amount\nAda,London,120\nGrace,New York,95'}
            value={text}
            onInput={e => setText(e.currentTarget.value)}
            onKeyDown={e => {
              if ((e.ctrlKey || e.metaKey) && e.key === 'Enter' && text.trim()) importPastedText(text);
            }}
          />
          <div class="btn-row">
            <button class="btn primary" disabled={!text.trim()} onClick={() => importPastedText(text)}>
              <Icon name="check" size={14} /> Load pasted data
            </button>
            <button class="btn" onClick={() => fileInput.current?.click()}>
              <Icon name="upload" size={14} /> Choose a file…
            </button>
            <button class="btn ghost" onClick={() => openImport('paste')}>
              <Icon name="sliders" size={14} /> Import options…
            </button>
            <input
              ref={fileInput}
              type="file"
              hidden
              accept=".csv,.tsv,.txt,.tab,.psv,.dat,text/csv,text/tab-separated-values,text/plain"
              onChange={e => {
                const file = e.currentTarget.files?.[0];
                if (file) importFile(file);
                e.currentTarget.value = '';
              }}
            />
          </div>
        </div>
        <p style={{ fontWeight: 600, color: 'var(--text)' }}>Or try a sample dataset</p>
        <div class="sample-grid">
          {SAMPLES.map(s => (
            <button key={s.id} class="sample-card" onClick={() => importSample(s.id)} data-sample={s.id}>
              <strong>{s.name}</strong>
              <span>{s.description}</span>
            </button>
          ))}
        </div>
        <p class="privacy-note">
          <Icon name="lock" size={14} /> Your data is processed only in this browser. It is never uploaded, logged or saved.
        </p>
      </div>
    </div>
  );
}

function Toasts() {
  const toasts = useSelector(store, s => s.toasts);
  return (
    <div class="toasts" aria-live="polite" aria-relevant="additions">
      {toasts.map(t => (
        <div key={t.id} class={cx('toast', t.kind)} role={t.kind === 'error' ? 'alert' : 'status'}>
          <Icon name={t.kind === 'error' ? 'alert' : t.kind === 'success' ? 'check' : 'info'} />
          <span class="msg">{t.message}</span>
          <button class="icon-btn" aria-label="Dismiss" onClick={() => dismissToast(t.id)}>
            <Icon name="x" size={14} />
          </button>
        </div>
      ))}
    </div>
  );
}

function BusyOverlay() {
  const busy = useSelector(store, s => s.busy);
  const [visible, setVisible] = useState(false);
  // Only show the overlay for operations that take a noticeable time.
  useEffect(() => {
    if (!busy) return setVisible(false);
    const timer = setTimeout(() => setVisible(true), 150);
    return () => clearTimeout(timer);
  }, [busy !== null]);
  if (!busy || !visible) return null;
  return (
    <div class="busy-overlay" role="status" aria-live="polite">
      <div class="busy-card">
        <span class="spinner" aria-hidden="true" />
        <span>{busy.label}</span>
        {busy.cancel && (
          <button class="btn small" onClick={busy.cancel}>
            <Icon name="stop" size={14} /> Cancel
          </button>
        )}
      </div>
    </div>
  );
}

function useGlobalShortcuts(toggleFullscreen: () => void) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const state = getState();
      const mod = e.ctrlKey || e.metaKey;
      if (state.dialog) return; // dialogs handle their own keys
      if (e.altKey && !mod && /^Digit[1-7]$/.test(e.code)) {
        e.preventDefault();
        setTab(TABS[Number(e.code.slice(5)) - 1].id);
        return;
      }
      const editable = isEditable(e.target);
      if (mod && !e.altKey) {
        const key = e.key.toLowerCase();
        if (key === 'o') {
          e.preventDefault();
          openImport('file');
        } else if (key === 'e' && state.dataset) {
          e.preventDefault();
          openDialog('export');
        } else if (key === 'b') {
          e.preventDefault();
          toggleSidePanel();
        } else if (key === 'f' && state.dataset && state.activeTab === 'explorer') {
          e.preventDefault();
          window.dispatchEvent(new Event('csv-explorer:focus-search'));
        } else if (!editable && key === 'z' && !e.shiftKey) {
          e.preventDefault();
          undo();
        } else if (!editable && ((key === 'z' && e.shiftKey) || key === 'y')) {
          e.preventDefault();
          void redo();
        }
        return;
      }
      if (editable) return;
      if (e.key === '?') {
        e.preventDefault();
        openDialog('shortcuts');
      } else if (e.key === 'Escape' && document.querySelector('.app.fullscreen')) {
        toggleFullscreen();
      }
    };
    // Paste anywhere (outside text fields) imports the clipboard text.
    const onPaste = (e: ClipboardEvent) => {
      if (isEditable(e.target) || getState().dialog) return;
      const text = e.clipboardData?.getData('text/plain') ?? '';
      if (!text.trim()) return;
      if (getState().dataset && !text.includes('\n')) return; // a single value is not a dataset
      e.preventDefault();
      importPastedText(text);
    };
    window.addEventListener('keydown', onKey);
    window.addEventListener('paste', onPaste);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('paste', onPaste);
    };
  }, [toggleFullscreen]);
}

function useDragAndDrop() {
  const [dragging, setDragging] = useState(false);
  useEffect(() => {
    let depth = 0;
    const hasFiles = (e: DragEvent) => [...(e.dataTransfer?.types ?? [])].includes('Files');
    const onEnter = (e: DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      depth++;
      setDragging(true);
    };
    const onOver = (e: DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      e.dataTransfer!.dropEffect = 'copy';
    };
    const onLeave = (e: DragEvent) => {
      if (!hasFiles(e)) return;
      depth = Math.max(0, depth - 1);
      if (depth === 0) setDragging(false);
    };
    const onDrop = (e: DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      depth = 0;
      setDragging(false);
      const file = e.dataTransfer?.files[0];
      if (file) importFile(file);
    };
    window.addEventListener('dragenter', onEnter);
    window.addEventListener('dragover', onOver);
    window.addEventListener('dragleave', onLeave);
    window.addEventListener('drop', onDrop);
    return () => {
      window.removeEventListener('dragenter', onEnter);
      window.removeEventListener('dragover', onOver);
      window.removeEventListener('dragleave', onLeave);
      window.removeEventListener('drop', onDrop);
    };
  }, []);
  return dragging;
}

export function App() {
  useTheme();
  const hasData = useSelector(store, s => s.dataset !== null);
  const active = useSelector(store, s => s.activeTab);
  const dialog = useSelector(store, s => s.dialog);
  const [fullscreen, setFullscreen] = useState(false);
  const dragging = useDragAndDrop();

  const toggleFullscreen = () => {
    setFullscreen(f => {
      const next = !f;
      // Use the browser's full screen when allowed; the layout also expands on its own.
      if (next && document.documentElement.requestFullscreen && !document.fullscreenElement) {
        document.documentElement.requestFullscreen().catch(() => {});
      } else if (!next && document.fullscreenElement) {
        document.exitFullscreen().catch(() => {});
      }
      return next;
    });
  };
  useEffect(() => {
    const onChange = () => {
      if (!document.fullscreenElement) setFullscreen(false);
    };
    document.addEventListener('fullscreenchange', onChange);
    return () => document.removeEventListener('fullscreenchange', onChange);
  }, []);
  useGlobalShortcuts(toggleFullscreen);

  const View = VIEWS[active];
  return (
    <div class={cx('app', fullscreen && 'fullscreen')}>
      <Toolbar fullscreen={fullscreen} onFullscreen={toggleFullscreen} />
      {hasData ? <SummaryBar /> : <div />}
      {hasData ? <Tabs /> : <div />}
      <main class="app-main">
        <div class="app-main" id="workspace-panel" role={hasData ? 'tabpanel' : undefined} aria-labelledby={hasData ? `tab-${active}` : undefined}>
          {hasData ? <View /> : <EmptyState />}
        </div>
        <BusyOverlay />
      </main>
      <StatusBar />
      {dialog === 'import' && <ImportDialog />}
      {dialog === 'export' && <ExportDialog />}
      {dialog === 'settings' && <SettingsDialog />}
      {dialog === 'shortcuts' && <ShortcutsDialog />}
      <Toasts />
      {dragging && <div class="drag-overlay">Drop a CSV or TSV file to open it</div>}
    </div>
  );
}
