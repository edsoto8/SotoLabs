import { Fragment } from 'preact';
import { useMemo, useState } from 'preact/hooks';
import { takeRows } from '../../core/dataset';
import { compileExpression, FUNCTIONS } from '../../core/expression';
import { formatCount, TYPE_BADGES, TYPE_LABELS } from '../../core/format';
import { applyStep, describeStep, TRANSFORM_LABELS, type CaseMode, type TransformKind, type TransformStep } from '../../core/transform';
import { DATA_TYPES, type DataType, type Dataset } from '../../core/types';
import { applyTransform, redo, resetTransforms, store, undo } from '../../state/app';
import { createStore, useSelector } from '../../state/store';
import { Icon, type IconName } from '../components/Icon';
import { ResultGrid } from '../components/ResultGrid';
import { cx, modKey } from '../util';
import { Workspace } from './Workspace';

/** Transformations: non-destructive steps with undo, redo and reset. */

const OPERATIONS: { kind: TransformKind; icon: IconName; hint: string }[] = [
  { kind: 'removeDuplicates', icon: 'rows', hint: 'Keep the first of identical rows' },
  { kind: 'removeEmptyRows', icon: 'rows', hint: 'Drop rows where every cell is empty' },
  { kind: 'removeColumns', icon: 'trash', hint: 'Drop columns you do not need' },
  { kind: 'renameColumn', icon: 'columns', hint: 'Give a column a new name' },
  { kind: 'trim', icon: 'sliders', hint: 'Strip leading and trailing spaces' },
  { kind: 'changeCase', icon: 'sliders', hint: 'UPPER, lower or Title Case' },
  { kind: 'findReplace', icon: 'search', hint: 'Replace text in cells' },
  { kind: 'changeType', icon: 'sliders', hint: 'Treat a column as number, date, …' },
  { kind: 'splitColumn', icon: 'columns', hint: 'Split text into several columns' },
  { kind: 'combineColumns', icon: 'columns', hint: 'Join columns into one' },
  { kind: 'calculatedColumn', icon: 'sigma', hint: 'New column from a formula' },
  { kind: 'replaceNulls', icon: 'wand', hint: 'Fill empty cells with a value' },
];

interface FormState {
  columnIds: string[];
  columnId: string;
  name: string;
  find: string;
  replace: string;
  matchCase: boolean;
  wholeCell: boolean;
  mode: CaseMode;
  type: DataType;
  delimiter: string;
  maxParts: number;
  keep: boolean;
  separator: string;
  expression: string;
  value: string;
}

const EMPTY_FORM: FormState = {
  columnIds: [],
  columnId: '',
  name: '',
  find: '',
  replace: '',
  matchCase: false,
  wholeCell: false,
  mode: 'upper',
  type: 'text',
  delimiter: ',',
  maxParts: 10,
  keep: true,
  separator: ' ',
  expression: '',
  value: '',
};

const local = createStore<{ kind: TransformKind; form: FormState }>({ kind: 'calculatedColumn', form: EMPTY_FORM });

const PREVIEW_ROWS = 100;

function buildStep(kind: TransformKind, f: FormState): TransformStep | string {
  const needColumns = () => (f.columnIds.length ? null : 'Choose at least one column.');
  switch (kind) {
    case 'removeDuplicates':
      return { kind, columnIds: f.columnIds.length ? f.columnIds : undefined };
    case 'removeEmptyRows':
      return { kind };
    case 'removeColumns':
      return needColumns() ?? { kind, columnIds: f.columnIds };
    case 'renameColumn':
      if (!f.columnId) return 'Choose a column.';
      if (!f.name.trim()) return 'Enter the new name.';
      return { kind, columnId: f.columnId, name: f.name.trim() };
    case 'trim':
      return needColumns() ?? { kind, columnIds: f.columnIds };
    case 'changeCase':
      return needColumns() ?? { kind, columnIds: f.columnIds, mode: f.mode };
    case 'findReplace':
      if (f.find === '') return 'Enter the text to find.';
      return needColumns() ?? { kind, columnIds: f.columnIds, find: f.find, replace: f.replace, matchCase: f.matchCase, wholeCell: f.wholeCell };
    case 'changeType':
      if (!f.columnId) return 'Choose a column.';
      return { kind, columnId: f.columnId, type: f.type };
    case 'splitColumn':
      if (!f.columnId) return 'Choose a column.';
      if (f.delimiter === '') return 'Enter the delimiter to split on.';
      return { kind, columnId: f.columnId, delimiter: f.delimiter, maxParts: f.maxParts, keepOriginal: f.keep };
    case 'combineColumns':
      if (f.columnIds.length < 2) return 'Choose at least two columns.';
      if (!f.name.trim()) return 'Enter a name for the new column.';
      return { kind, columnIds: f.columnIds, separator: f.separator, name: f.name.trim(), keepOriginals: f.keep };
    case 'calculatedColumn':
      if (!f.name.trim()) return 'Enter a name for the new column.';
      if (!f.expression.trim()) return 'Enter a formula.';
      return { kind, name: f.name.trim(), expression: f.expression };
    case 'replaceNulls':
      return needColumns() ?? { kind, columnIds: f.columnIds, value: f.value };
  }
}

function MultiColumnSelect(props: { dataset: Dataset; selected: string[]; onChange: (ids: string[]) => void; label: string; optional?: string }) {
  const { dataset, selected } = props;
  return (
    <fieldset class="field" style={{ border: 0, padding: 0, margin: '0 0 10px' }}>
      <legend class="field-label" style={{ display: 'flex', gap: 8, width: '100%' }}>
        <span style={{ flex: 1 }}>
          {props.label} {props.optional && <span class="muted">({props.optional})</span>}
        </span>
        <button type="button" class="btn ghost small" onClick={() => props.onChange(dataset.columns.map(c => c.id))}>
          All
        </button>
        <button type="button" class="btn ghost small" onClick={() => props.onChange([])}>
          None
        </button>
      </legend>
      <div class="select-list" style={{ maxHeight: 180 }}>
        {dataset.columns.map(c => (
          <label key={c.id} class="checkbox">
            <input
              type="checkbox"
              checked={selected.includes(c.id)}
              onChange={e => props.onChange(e.currentTarget.checked ? [...selected, c.id] : selected.filter(id => id !== c.id))}
            />
            <span class={`badge ${c.type}`}>{TYPE_BADGES[c.type]}</span> {c.name}
          </label>
        ))}
      </div>
    </fieldset>
  );
}

function ColumnSelect(props: { dataset: Dataset; value: string; onChange: (id: string) => void; label?: string }) {
  return (
    <label class="field">
      <span class="field-label">{props.label ?? 'Column'}</span>
      <select class="select" value={props.value} onChange={e => props.onChange(e.currentTarget.value)}>
        <option value="">Choose a column…</option>
        {props.dataset.columns.map(c => (
          <option key={c.id} value={c.id}>
            {c.name} ({TYPE_LABELS[c.type]})
          </option>
        ))}
      </select>
    </label>
  );
}

function ExpressionHelp({ dataset, onInsert }: { dataset: Dataset; onInsert: (text: string) => void }) {
  const [open, setOpen] = useState(false);
  return (
    <details class="section" open={open} onToggle={e => setOpen((e.currentTarget as HTMLDetailsElement).open)} style={{ marginTop: 10 }}>
      <summary style={{ cursor: 'pointer', fontWeight: 600 }}>Formula reference</summary>
      <p class="hint">
        Refer to columns by name, in [brackets] when the name has spaces: <code class="mono">[Unit Price] * Quantity</code>. Text goes in quotes. Operators:{' '}
        <code class="mono">+ - * / % ^</code>, <code class="mono">&amp;</code> joins text, comparisons <code class="mono">= != &lt; &lt;= &gt; &gt;=</code>,{' '}
        <code class="mono">AND OR NOT</code>. Formulas are evaluated by a built-in parser; they cannot run code.
      </p>
      <div class="chips" style={{ marginBottom: 8 }}>
        {dataset.columns.slice(0, 40).map(c => (
          <button key={c.id} type="button" class="chip" onClick={() => onInsert(/^[A-Za-z_][A-Za-z0-9_]*$/.test(c.name) ? c.name : `[${c.name}]`)}>
            {c.name}
          </button>
        ))}
      </div>
      <dl class="kv" style={{ gridTemplateColumns: 'minmax(160px, auto) 1fr' }}>
        {[...FUNCTIONS.entries()].map(([name, def]) => (
          <Fragment key={name}>
            <dt>
              <button type="button" class="chip mono" onClick={() => onInsert(`${name}(`)}>
                {def.signature}
              </button>
            </dt>
            <dd style={{ textAlign: 'left' }}>{def.description}</dd>
          </Fragment>
        ))}
      </dl>
    </details>
  );
}

function OperationForm({ dataset, kind, form }: { dataset: Dataset; kind: TransformKind; form: FormState }) {
  const set = (patch: Partial<FormState>) => local.set(s => ({ form: { ...s.form, ...patch } }));
  const exprCheck = useMemo(() => {
    if (kind !== 'calculatedColumn' || !form.expression.trim()) return null;
    try {
      compileExpression(form.expression, dataset);
      return null;
    } catch (e) {
      return e instanceof Error ? e.message : String(e);
    }
  }, [kind, form.expression, dataset]);

  switch (kind) {
    case 'removeDuplicates':
      return (
        <MultiColumnSelect dataset={dataset} label="Compare columns" optional="none selected = whole row" selected={form.columnIds} onChange={columnIds => set({ columnIds })} />
      );
    case 'removeEmptyRows':
      return <p class="hint">Rows where every cell is empty are removed. Rows with at least one value are kept.</p>;
    case 'removeColumns':
    case 'trim':
    case 'replaceNulls':
      return (
        <>
          <MultiColumnSelect dataset={dataset} label="Columns" selected={form.columnIds} onChange={columnIds => set({ columnIds })} />
          {kind === 'replaceNulls' && (
            <label class="field">
              <span class="field-label">Replace empty cells with</span>
              <input class="input" value={form.value} onInput={e => set({ value: e.currentTarget.value })} placeholder="e.g. 0 or Unknown" />
            </label>
          )}
        </>
      );
    case 'changeCase':
      return (
        <>
          <MultiColumnSelect dataset={dataset} label="Columns" selected={form.columnIds} onChange={columnIds => set({ columnIds })} />
          <div class="segmented" role="group" aria-label="Case">
            {(['upper', 'lower', 'title'] as CaseMode[]).map(m => (
              <button key={m} type="button" aria-pressed={form.mode === m} onClick={() => set({ mode: m })}>
                {m === 'upper' ? 'UPPERCASE' : m === 'lower' ? 'lowercase' : 'Title Case'}
              </button>
            ))}
          </div>
        </>
      );
    case 'findReplace':
      return (
        <>
          <MultiColumnSelect dataset={dataset} label="Columns" selected={form.columnIds} onChange={columnIds => set({ columnIds })} />
          <div class="field-row">
            <label class="field" style={{ flex: 1 }}>
              <span class="field-label">Find</span>
              <input class="input" value={form.find} onInput={e => set({ find: e.currentTarget.value })} />
            </label>
            <label class="field" style={{ flex: 1 }}>
              <span class="field-label">Replace with</span>
              <input class="input" value={form.replace} onInput={e => set({ replace: e.currentTarget.value })} />
            </label>
          </div>
          <label class="checkbox">
            <input type="checkbox" checked={form.matchCase} onChange={e => set({ matchCase: e.currentTarget.checked })} /> Match case
          </label>
          <label class="checkbox">
            <input type="checkbox" checked={form.wholeCell} onChange={e => set({ wholeCell: e.currentTarget.checked })} /> Match the whole cell only
          </label>
        </>
      );
    case 'renameColumn':
      return (
        <>
          <ColumnSelect dataset={dataset} value={form.columnId} onChange={columnId => set({ columnId, name: dataset.columns.find(c => c.id === columnId)?.name ?? '' })} />
          <label class="field">
            <span class="field-label">New name</span>
            <input class="input" value={form.name} onInput={e => set({ name: e.currentTarget.value })} />
          </label>
        </>
      );
    case 'changeType':
      return (
        <>
          <ColumnSelect dataset={dataset} value={form.columnId} onChange={columnId => set({ columnId })} />
          <div class="segmented" role="group" aria-label="New type">
            {DATA_TYPES.map(t => (
              <button key={t} type="button" aria-pressed={form.type === t} onClick={() => set({ type: t })}>
                {TYPE_LABELS[t]}
              </button>
            ))}
          </div>
          <p class="hint">Values that do not fit the new type are kept as text and highlighted as invalid; nothing is lost.</p>
        </>
      );
    case 'splitColumn':
      return (
        <>
          <ColumnSelect dataset={dataset} value={form.columnId} onChange={columnId => set({ columnId })} />
          <div class="field-row">
            <label class="field" style={{ flex: 1 }}>
              <span class="field-label">Split on</span>
              <input class="input mono" value={form.delimiter} onInput={e => set({ delimiter: e.currentTarget.value })} />
            </label>
            <label class="field" style={{ width: 120 }}>
              <span class="field-label">Max parts</span>
              <input class="input" type="number" min={2} max={50} value={form.maxParts} onInput={e => set({ maxParts: Math.max(2, Math.min(50, Number(e.currentTarget.value) || 2)) })} />
            </label>
          </div>
          <label class="checkbox">
            <input type="checkbox" checked={form.keep} onChange={e => set({ keep: e.currentTarget.checked })} /> Keep the original column
          </label>
        </>
      );
    case 'combineColumns':
      return (
        <>
          <MultiColumnSelect dataset={dataset} label="Columns (in this order)" selected={form.columnIds} onChange={columnIds => set({ columnIds })} />
          <div class="field-row">
            <label class="field" style={{ flex: 1 }}>
              <span class="field-label">New column name</span>
              <input class="input" value={form.name} onInput={e => set({ name: e.currentTarget.value })} />
            </label>
            <label class="field" style={{ width: 120 }}>
              <span class="field-label">Separator</span>
              <input class="input mono" value={form.separator} onInput={e => set({ separator: e.currentTarget.value })} />
            </label>
          </div>
          <label class="checkbox">
            <input type="checkbox" checked={form.keep} onChange={e => set({ keep: e.currentTarget.checked })} /> Keep the original columns
          </label>
        </>
      );
    case 'calculatedColumn':
      return (
        <>
          <label class="field">
            <span class="field-label">New column name</span>
            <input class="input" value={form.name} onInput={e => set({ name: e.currentTarget.value })} placeholder="e.g. Total" />
          </label>
          <label class="field">
            <span class="field-label">Formula</span>
            <textarea
              id="expression-input"
              class="input mono"
              rows={3}
              spellcheck={false}
              value={form.expression}
              onInput={e => set({ expression: e.currentTarget.value })}
              placeholder='e.g. [Unit Price] * Quantity  or  IF(Amount > 1000, "Large", "Small")'
              aria-invalid={!!exprCheck}
              aria-describedby="expression-status"
            />
          </label>
          <div id="expression-status" role="status">
            {exprCheck ? (
              <div class="callout error">{exprCheck}</div>
            ) : (
              form.expression.trim() && (
                <span class="hint" style={{ color: 'var(--success)' }}>
                  <Icon name="check" size={12} /> Formula is valid.
                </span>
              )
            )}
          </div>
          <ExpressionHelp
            dataset={dataset}
            onInsert={text => {
              const el = document.getElementById('expression-input') as HTMLTextAreaElement | null;
              const value = form.expression;
              const at = el?.selectionStart ?? value.length;
              const end = el?.selectionEnd ?? at;
              set({ expression: value.slice(0, at) + text + value.slice(end) });
              requestAnimationFrame(() => {
                el?.focus();
                el?.setSelectionRange(at + text.length, at + text.length);
              });
            }}
          />
        </>
      );
  }
}

function History() {
  const labels = useSelector(store, s => s.stepLabels);
  const redoSteps = useSelector(store, s => s.redoSteps);
  const original = useSelector(store, s => s.original);
  const dataset = useSelector(store, s => s.dataset);
  return (
    <div class="panel-section">
      <h3>Applied steps</h3>
      <div class="btn-row" style={{ marginBottom: 10 }}>
        <button class="btn small" onClick={undo} disabled={labels.length === 0} title={`Undo (${modKey}+Z)`}>
          <Icon name="undo" size={14} /> Undo
        </button>
        <button class="btn small" onClick={() => void redo()} disabled={redoSteps.length === 0} title={`Redo (${modKey}+Shift+Z)`}>
          <Icon name="redo" size={14} /> Redo
        </button>
        <button
          class="btn small danger"
          disabled={labels.length === 0}
          onClick={() => {
            if (confirm('Remove all transformations and go back to the original data?')) resetTransforms();
          }}
        >
          <Icon name="refresh" size={14} /> Reset
        </button>
      </div>
      <ol class="step-list" aria-label="Transformation history">
        <li class="origin">
          <span class="what">Original import</span>
          {original && (
            <span class="muted">
              {formatCount(original.rowCount)} rows · {original.columns.length} columns
            </span>
          )}
        </li>
        {labels.map((label, i) => (
          <li key={i}>
            <span class="what">{label}</span>
            {i === labels.length - 1 && dataset && (
              <span class="muted">
                {formatCount(dataset.rowCount)} rows · {dataset.columns.length} columns
              </span>
            )}
          </li>
        ))}
        {[...redoSteps].reverse().map((step, i) => (
          <li key={`r${i}`} class="undone" title="Undone — use Redo to re-apply">
            <span class="what">{TRANSFORM_LABELS[step.kind]}</span>
            <span class="muted">undone</span>
          </li>
        ))}
      </ol>
      <p class="hint">The original import is never changed. Every view, export and the SQL table use the data after these steps.</p>
    </div>
  );
}

export function TransformView() {
  const dataset = useSelector(store, s => s.dataset);
  const { kind, form } = useSelector(local, s => s);
  const [preview, setPreview] = useState<{ dataset: Dataset; label: string; rows: number } | null>(null);
  const [error, setError] = useState<string | null>(null);

  if (!dataset) return null;
  const step = buildStep(kind, form);
  const invalid = typeof step === 'string' ? step : null;

  const choose = (k: TransformKind) => {
    local.set({ kind: k });
    setPreview(null);
    setError(null);
  };

  const runPreview = () => {
    if (typeof step === 'string') return;
    try {
      const sample = takeRows(dataset, Uint32Array.from({ length: Math.min(PREVIEW_ROWS, dataset.rowCount) }, (_, i) => i));
      const result = applyStep(sample, step);
      setPreview({ dataset: result, label: describeStep(step, dataset), rows: sample.rowCount });
      setError(null);
    } catch (e) {
      setPreview(null);
      setError(e instanceof Error ? e.message : String(e));
    }
  };

  const apply = async () => {
    if (typeof step === 'string') return;
    const ok = await applyTransform(step);
    if (ok) {
      setPreview(null);
      setError(null);
      local.set(s => ({ form: { ...EMPTY_FORM, mode: s.form.mode, type: s.form.type } }));
    }
  };

  return (
    <Workspace side={<History />} scroll>
      <div class="page-title">
        <h1>
          <Icon name="wand" /> Transformations
        </h1>
        <span class="hint">Each step creates a new version of the data. Undo, redo or reset at any time.</span>
      </div>
      <div class="sample-grid" role="radiogroup" aria-label="Transformation" style={{ marginBottom: 14 }}>
        {OPERATIONS.map(op => (
          <button key={op.kind} role="radio" aria-checked={kind === op.kind} class={cx('sample-card', kind === op.kind && 'active')} onClick={() => choose(op.kind)}>
            <strong>
              <Icon name={op.icon} size={14} /> {TRANSFORM_LABELS[op.kind]}
            </strong>
            <span class="muted">{op.hint}</span>
          </button>
        ))}
      </div>
      <section class="section">
        <h2>{TRANSFORM_LABELS[kind]}</h2>
        <form
          onSubmit={e => {
            e.preventDefault();
            void apply();
          }}
        >
          <OperationForm dataset={dataset} kind={kind} form={form} />
          {error && (
            <div class="callout error" role="alert">
              {error}
            </div>
          )}
          <div class="btn-row" style={{ marginTop: 12 }}>
            <button type="submit" class="btn primary" disabled={!!invalid} title={invalid ?? undefined}>
              <Icon name="check" size={14} /> Apply step
            </button>
            <button type="button" class="btn" disabled={!!invalid} onClick={runPreview}>
              <Icon name="eye" size={14} /> Preview
            </button>
            {invalid && <span class="hint">{invalid}</span>}
          </div>
        </form>
      </section>
      {preview && (
        <section class="section" style={{ marginTop: 14 }}>
          <h2>
            Preview: {preview.label}{' '}
            <span class="muted" style={{ fontWeight: 400 }}>
              (first {formatCount(preview.rows)} rows → {formatCount(preview.dataset.rowCount)} rows, {preview.dataset.columns.length} columns)
            </span>
          </h2>
          <div style={{ height: 300, display: 'flex', flexDirection: 'column' }}>
            <ResultGrid dataset={preview.dataset} ariaLabel="Transformation preview" />
          </div>
        </section>
      )}
    </Workspace>
  );
}
