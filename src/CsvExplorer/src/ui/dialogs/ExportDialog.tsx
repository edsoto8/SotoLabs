import { useState } from 'preact/hooks';
import { EXPORT_FORMATS, type ExportFormat } from '../../core/export';
import { openDialog, setSafeExport, store } from '../../state/app';
import { useSelector } from '../../state/store';
import { Dialog } from '../components/Overlay';
import { exportTo } from '../util';
import { orderedColumnIds } from '../views/explorerColumns';

type Scope = 'filtered' | 'selected' | 'transformed' | 'original';

/** Export of the main dataset: original, transformed, filtered (as shown) or selected rows. */
export function ExportDialog() {
  const state = useSelector(store, s => s);
  const [scope, setScope] = useState<Scope>(state.selectedRows.size > 0 ? 'selected' : 'filtered');
  const [format, setFormat] = useState<ExportFormat | 'clipboard'>('csv');
  const [visibleOnly, setVisibleOnly] = useState(true);
  const { dataset, original } = state;
  if (!dataset || !original) return null;

  const transformed = state.steps.length > 0;
  // Selected rows hidden by the current filters are not exported, so do not count them.
  let selectedShown = 0;
  if (state.selectedRows.size > 0) for (let i = 0; i < state.view.length; i++) if (state.selectedRows.has(state.view[i])) selectedShown++;
  const scopes: { id: Scope; label: string; rows: number; disabled?: boolean; hint: string }[] = [
    { id: 'filtered', label: 'Filtered rows, as shown', rows: state.view.length, hint: 'Current filters, search, sort and column layout.' },
    { id: 'selected', label: 'Selected rows', rows: selectedShown, disabled: selectedShown === 0, hint: 'Rows ticked in the grid that match the current filters, in display order.' },
    { id: 'transformed', label: 'Transformed dataset', rows: dataset.rowCount, disabled: !transformed, hint: 'All rows after your transformations, unfiltered.' },
    { id: 'original', label: 'Original import', rows: original.rowCount, hint: 'Exactly what was imported, before transformations.' },
  ];

  const run = () => {
    const usesLayout = scope === 'filtered' || scope === 'selected';
    const source = scope === 'original' ? original : dataset;
    const rows =
      scope === 'filtered'
        ? state.view
        : scope === 'selected'
          ? state.view.filter(r => state.selectedRows.has(r))
          : undefined;
    const columnIds = usesLayout && visibleOnly ? orderedColumnIds(state, true) : undefined;
    const name = `${state.importInfo?.name ?? 'data'}${scope === 'original' ? '' : `-${scope}`}`;
    exportTo(source, format, { rows, columnIds, safe: state.safeExport }, name);
    openDialog(null);
  };

  return (
    <Dialog
      title="Export data"
      narrow
      onClose={() => openDialog(null)}
      footer={
        <>
          <button class="btn" onClick={() => openDialog(null)}>
            Cancel
          </button>
          <button class="btn primary" onClick={run}>
            {format === 'clipboard' ? 'Copy' : 'Download'}
          </button>
        </>
      }
    >
      <fieldset class="field" style={{ border: 'none', padding: 0, margin: '0 0 12px' }}>
        <legend class="field-label" style={{ marginBottom: 6 }}>
          What to export
        </legend>
        {scopes.map(s => (
          <label key={s.id} class="checkbox" style={{ alignItems: 'flex-start', marginBottom: 6, opacity: s.disabled ? 0.5 : 1 }}>
            <input type="radio" name="scope" checked={scope === s.id} disabled={s.disabled} onChange={() => setScope(s.id)} />
            <span>
              {s.label} <span class="muted">({s.rows.toLocaleString('en-US')} rows)</span>
              <br />
              <span class="hint">{s.hint}</span>
            </span>
          </label>
        ))}
      </fieldset>

      <div class="field">
        <label for="export-format">Format</label>
        <select id="export-format" class="select" value={format} onChange={e => setFormat(e.currentTarget.value as ExportFormat | 'clipboard')}>
          {EXPORT_FORMATS.map(f => (
            <option key={f.format} value={f.format}>
              {f.label}
            </option>
          ))}
          <option value="clipboard">Copy to clipboard (tab-separated)</option>
        </select>
      </div>

      {(scope === 'filtered' || scope === 'selected') && (
        <label class="checkbox" style={{ marginBottom: 8 }}>
          <input type="checkbox" checked={visibleOnly} onChange={e => setVisibleOnly(e.currentTarget.checked)} />
          Only visible columns, in grid order
        </label>
      )}
      <label class="checkbox">
        <input type="checkbox" checked={state.safeExport} onChange={e => setSafeExport(e.currentTarget.checked)} />
        Spreadsheet-safe (protect against formula injection)
      </label>
      <p class="hint" style={{ margin: '4px 0 0 22px' }}>
        Values starting with =, +, -, @ or a tab are prefixed with an apostrophe so Excel and Sheets treat them as text. Plain numbers are not changed.
      </p>
    </Dialog>
  );
}
