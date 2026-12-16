import { autocompletion } from '@codemirror/autocomplete';
import { defaultKeymap, history, historyKeymap, indentWithTab } from '@codemirror/commands';
import { SQLite, sql } from '@codemirror/lang-sql';
import { bracketMatching, HighlightStyle, syntaxHighlighting } from '@codemirror/language';
import { EditorState } from '@codemirror/state';
import { EditorView, keymap, lineNumbers, placeholder } from '@codemirror/view';
import { tags } from '@lezer/highlight';
import { useEffect, useMemo, useRef, useState } from 'preact/hooks';
import { columnFromValues } from '../../core/dataset';
import { formatCount, formatDuration, TYPE_BADGES } from '../../core/format';
import type { Dataset } from '../../core/types';
import { EXAMPLE_QUERIES, quoteIdent, SQL_TYPES, TABLE_NAME, type QueryResult } from '../../sql/engine';
import { cancel, getEngineVersion, query, SqlCancelledError } from '../../sql/sqlClient';
import { store } from '../../state/app';
import { createStore, useSelector } from '../../state/store';
import { ExportButton } from '../components/ExportButton';
import { Icon } from '../components/Icon';
import { Menu, useMenu } from '../components/Overlay';
import { ResultGrid } from '../components/ResultGrid';
import { modKey } from '../util';
import { Workspace } from './Workspace';

/** SQL Workspace: query the current data with SQLite (WebAssembly, in a worker). */

interface HistoryEntry {
  sql: string;
  ok: boolean;
  rows: number;
  ms: number;
  at: number;
}

interface SqlState {
  text: string | null;
  running: boolean;
  phase: string;
  result: { query: QueryResult; dataset: Dataset } | null;
  error: string | null;
  /** Session-only history; it is never saved. */
  history: HistoryEntry[];
}

const local = createStore<SqlState>({ text: null, running: false, phase: '', result: null, error: null, history: [] });

const highlight = HighlightStyle.define([
  { tag: tags.keyword, color: 'var(--accent)', fontWeight: '600' },
  { tag: [tags.string, tags.special(tags.string)], color: 'var(--success)' },
  { tag: [tags.number, tags.bool, tags.null], color: 'var(--warn)' },
  { tag: tags.comment, color: 'var(--faint)', fontStyle: 'italic' },
  { tag: [tags.function(tags.variableName), tags.standard(tags.name)], color: 'var(--series-7)' },
  { tag: [tags.special(tags.name), tags.quote], color: 'var(--series-1)' },
  { tag: tags.operator, color: 'var(--muted)' },
]);

const editorTheme = EditorView.theme({
  '&': { backgroundColor: 'var(--surface)', color: 'var(--text)', fontSize: '13px' },
  '.cm-content': { fontFamily: 'var(--mono)', caretColor: 'var(--text)' },
  '.cm-gutters': { backgroundColor: 'var(--surface-2)', color: 'var(--faint)', border: 'none' },
  '.cm-activeLine': { backgroundColor: 'transparent' },
  '&.cm-focused .cm-selectionBackground, .cm-selectionBackground, ::selection': { backgroundColor: 'var(--grid-selected) !important' },
  '.cm-cursor': { borderLeftColor: 'var(--text)' },
  '.cm-tooltip': { backgroundColor: 'var(--surface)', border: '1px solid var(--border)', color: 'var(--text)' },
  '.cm-tooltip-autocomplete ul li[aria-selected]': { backgroundColor: 'var(--accent)', color: 'var(--accent-text)' },
});

function resultToDataset(result: QueryResult): Dataset {
  const seen = new Map<string, number>();
  const columns = result.columns.map((name, c) => {
    const n = seen.get(name.toLowerCase()) ?? 0;
    seen.set(name.toLowerCase(), n + 1);
    const values = result.rows.map(r => r[c]);
    return columnFromValues(`q${c}`, n ? `${name} (${n + 1})` : name, values);
  });
  return { name: 'SQL results', columns, rowCount: result.rows.length };
}

async function execute(dataset: Dataset, text: string) {
  if (local.get().running) return;
  const sqlText = text.trim();
  if (!sqlText) {
    local.set({ error: 'Enter a SQL query to run.' });
    return;
  }
  local.set({ running: true, error: null, phase: 'Starting the SQL engine…' });
  const started = performance.now();
  try {
    const result = await query(dataset, sqlText, done =>
      local.set({ phase: `Loading data into SQLite… ${formatCount(done)} of ${formatCount(dataset.rowCount)} rows` }),
    );
    const ds = resultToDataset(result);
    local.set(s => ({
      result: { query: result, dataset: ds },
      history: [{ sql: sqlText, ok: true, rows: result.rowCount, ms: result.ms, at: Date.now() }, ...s.history].slice(0, 50),
    }));
  } catch (e) {
    const message = e instanceof SqlCancelledError ? 'Query cancelled.' : e instanceof Error ? e.message : String(e);
    local.set(s => ({
      error: message,
      history: [{ sql: sqlText, ok: false, rows: 0, ms: performance.now() - started, at: Date.now() }, ...s.history].slice(0, 50),
    }));
  } finally {
    local.set({ running: false, phase: '' });
  }
}

function Editor({ dataset, onRun, viewRef }: { dataset: Dataset; onRun: (text: string) => void; viewRef: { current: EditorView | null } }) {
  const host = useRef<HTMLDivElement>(null);
  const runRef = useRef(onRun);
  runRef.current = onRun;

  useEffect(() => {
    const schema = { [TABLE_NAME]: dataset.columns.map(c => c.name) };
    const initial = local.get().text ?? EXAMPLE_QUERIES[0].sql(dataset.columns);
    const view = new EditorView({
      parent: host.current!,
      state: EditorState.create({
        doc: initial,
        extensions: [
          lineNumbers(),
          history(),
          bracketMatching(),
          autocompletion(),
          sql({ dialect: SQLite, schema, defaultTable: TABLE_NAME, upperCaseKeywords: true }),
          syntaxHighlighting(highlight),
          editorTheme,
          placeholder('SELECT * FROM dataset LIMIT 100;'),
          EditorView.lineWrapping,
          EditorView.contentAttributes.of({ 'aria-label': 'SQL query editor' }),
          keymap.of([
            { key: 'Mod-Enter', preventDefault: true, run: v => (runRef.current(v.state.doc.toString()), true) },
            { key: 'Shift-Enter', preventDefault: true, run: v => (runRef.current(v.state.doc.toString()), true) },
            ...defaultKeymap,
            ...historyKeymap,
            indentWithTab,
          ]),
          EditorView.updateListener.of(u => {
            if (u.docChanged) local.set({ text: u.state.doc.toString() });
          }),
        ],
      }),
    });
    viewRef.current = view;
    return () => {
      view.destroy();
      viewRef.current = null;
    };
  }, [dataset]);

  return <div class="sql-editor" ref={host} />;
}

function setEditorText(view: EditorView | null, text: string) {
  if (!view) return;
  view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: text } });
  view.focus();
}

function insertText(view: EditorView | null, text: string) {
  if (!view) return;
  const { from, to } = view.state.selection.main;
  view.dispatch({ changes: { from, to, insert: text }, selection: { anchor: from + text.length } });
  view.focus();
}

export default function SqlView() {
  const dataset = useSelector(store, s => s.dataset);
  const state = useSelector(local, s => s);
  const viewRef = useRef<EditorView | null>(null);
  const shownRows = useRef<Uint32Array | undefined>(undefined);
  const examples = useMenu();
  const [tab, setTab] = useState<'schema' | 'history'>('schema');
  const columns = useMemo(() => dataset?.columns ?? [], [dataset]);

  if (!dataset) return null;
  const run = (text: string) => void execute(dataset, text);
  const result = state.result;

  const side = (
    <>
      <div class="panel-tabs" role="tablist">
        <button role="tab" aria-selected={tab === 'schema'} class={tab === 'schema' ? 'active' : ''} onClick={() => setTab('schema')}>
          Schema
        </button>
        <button role="tab" aria-selected={tab === 'history'} class={tab === 'history' ? 'active' : ''} onClick={() => setTab('history')}>
          History ({state.history.length})
        </button>
      </div>
      {tab === 'schema' ? (
        <div class="panel-section">
          <h3>
            Table <code class="mono">{TABLE_NAME}</code>
          </h3>
          <p class="hint">
            {formatCount(dataset.rowCount)} rows of the current data (after transformations; Data Explorer filters are not applied). Click a column to
            insert its name.
          </p>
          <ul class="column-list" aria-label="Columns of the dataset table">
            {columns.map(c => (
              <li key={c.id}>
                <button class="col-insert" onClick={() => insertText(viewRef.current, quoteIdent(c.name))} title={`Insert ${quoteIdent(c.name)}`}>
                  <span class={`badge ${c.type}`}>{TYPE_BADGES[c.type]}</span>
                  <span class="name">{c.name}</span>
                  <span class="muted mono" style={{ fontSize: 11 }}>
                    {SQL_TYPES[c.type]}
                  </span>
                </button>
              </li>
            ))}
          </ul>
          <p class="hint">
            Dates are stored as ISO text (YYYY-MM-DD), so <code class="mono">strftime</code> and <code class="mono">date()</code> work. Booleans are 1 or 0.
          </p>
          <p class="hint">
            Statements that change the table (UPDATE, DELETE, …) only affect that run: the table is reloaded from your data before the next query. Use
            Transformations to change the data itself.
          </p>
        </div>
      ) : (
        <div class="panel-section">
          {state.history.length === 0 ? (
            <p class="hint">Queries you run appear here for this session only.</p>
          ) : (
            <ul class="history-list" aria-label="Query history">
              {state.history.map(h => (
                <li key={h.at}>
                  <button onClick={() => setEditorText(viewRef.current, h.sql)} title="Load into the editor">
                    <span class="mono">{h.sql.length > 160 ? h.sql.slice(0, 160) + '…' : h.sql}</span>
                    <span class="meta">
                      {h.ok ? <Icon name="check" size={12} /> : <Icon name="alert" size={12} />} {h.ok ? `${formatCount(h.rows)} rows` : 'failed'} ·{' '}
                      {formatDuration(h.ms)} · {new Date(h.at).toLocaleTimeString()}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </>
  );

  return (
    <Workspace side={side}>
      <div class="sql-layout">
        <div class="sql-toolbar">
          {state.running ? (
            <button class="btn danger small" onClick={() => cancel()}>
              <Icon name="stop" size={14} /> Cancel
            </button>
          ) : (
            <button class="btn primary small" onClick={() => run(viewRef.current?.state.doc.toString() ?? '')} title={`Run (${modKey}+Enter)`}>
              <Icon name="play" size={14} /> Run <span class="muted" style={{ fontSize: 11, color: 'inherit', opacity: 0.8 }}>{modKey}+Enter</span>
            </button>
          )}
          <button class="btn small" onClick={e => examples.openAt(e.currentTarget)} aria-haspopup="menu">
            <Icon name="code" size={14} /> Examples <Icon name="chevronDown" size={12} />
          </button>
          {state.running && <span class="muted">{state.phase || 'Running…'}</span>}
          {!state.running && result && (
            <span class="muted" role="status">
              {result.query.columns.length === 0
                ? `Done · ${result.query.statements} statement${result.query.statements === 1 ? '' : 's'}`
                : `${formatCount(result.query.rowCount)} row${result.query.rowCount === 1 ? '' : 's'}`}
              {result.query.truncated && ` (showing first ${formatCount(result.query.rows.length)})`} · {formatDuration(result.query.ms)}
            </span>
          )}
          <span style={{ flex: 1 }} />
          {getEngineVersion() && <span class="hint">SQLite {getEngineVersion()} · runs in your browser</span>}
          <ExportButton
            baseName={`${dataset.name}-query`}
            disabled={!result || result.dataset.columns.length === 0}
            getDataset={() => result?.dataset ?? null}
            getRows={() => shownRows.current}
          />
        </div>
        <Editor dataset={dataset} onRun={run} viewRef={viewRef} />
        <div class="sql-results">
          {state.error && (
            <div class="callout error" role="alert" style={{ margin: 10 }}>
              <strong>Query failed.</strong> {state.error}
            </div>
          )}
          {result && result.dataset.columns.length > 0 ? (
            <ResultGrid dataset={result.dataset} ariaLabel="Query results" onRowsChange={r => (shownRows.current = r)} emptyMessage="The query returned no rows." />
          ) : (
            !state.error && (
              <div class="empty-state">
                <Icon name="database" size={32} />
                <p>
                  Write a query against the <code class="mono">{TABLE_NAME}</code> table and press <kbd>{modKey}+Enter</kbd>.
                  {!result && ' The SQL engine loads the first time you run a query.'}
                </p>
              </div>
            )
          )}
        </div>
      </div>
      {examples.anchor && (
        <Menu
          anchor={examples.anchor}
          onClose={examples.close}
          label="Example queries"
          items={EXAMPLE_QUERIES.map(ex => ({
            label: ex.title,
            onSelect: () => setEditorText(viewRef.current, ex.sql(dataset.columns)),
          }))}
        />
      )}
    </Workspace>
  );
}
