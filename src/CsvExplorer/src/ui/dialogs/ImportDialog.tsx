import { useEffect, useMemo, useState } from 'preact/hooks';
import { DELIMITER_LABELS, parseText, type Delimiter, type ParseOptions } from '../../core/parser';
import { formatBytes, TYPE_BADGES } from '../../core/format';
import { SAMPLES } from '../../samples/samples';
import { getLastSource, getState, importData, openDialog, store } from '../../state/app';
import { useSelector } from '../../state/store';
import { decodeBytes } from '../../workers/decode';
import { Dialog } from '../components/Overlay';
import { Icon } from '../components/Icon';

export type ImportTab = 'paste' | 'file' | 'sample';

let initialTab: ImportTab = 'paste';
let reimport = false;

/** Opens the import dialog on a tab; `reimportCurrent` re-parses the current data with new options. */
export function openImport(tab: ImportTab = 'paste', reimportCurrent = false) {
  initialTab = tab;
  reimport = reimportCurrent;
  openDialog('import');
}

export function importSample(id: string) {
  const sample = SAMPLES.find(s => s.id === id);
  if (!sample) return;
  void importData({ text: sample.create() }, { delimiter: 'auto', header: 'auto' }, { name: sample.name, source: 'sample' });
}

export function importFile(file: File, options: ParseOptions = { delimiter: 'auto', header: 'auto' }) {
  void importData({ file }, options, { name: file.name, source: 'file' });
}

export function importPastedText(text: string, options: ParseOptions = { delimiter: 'auto', header: 'auto' }) {
  void importData({ text }, options, { name: 'Pasted data', source: 'paste' });
}

const PREVIEW_CHARS = 64 * 1024;

function Preview({ text, options }: { text: string; options: ParseOptions }) {
  const result = useMemo(() => {
    if (!text.trim()) return null;
    // Only the first part is parsed for the preview; the full import runs in a worker.
    const cut = text.length > PREVIEW_CHARS ? text.slice(0, text.lastIndexOf('\n', PREVIEW_CHARS) + 1 || PREVIEW_CHARS) : text;
    try {
      return parseText(cut, options);
    } catch {
      return null;
    }
  }, [text, options.delimiter, options.header]);

  if (!result) return <p class="hint">Paste or choose data to see a preview.</p>;
  const { dataset, delimiter, hasHeader } = result;
  const rows = Math.min(dataset.rowCount, 6);
  return (
    <div>
      <p class="hint" style={{ margin: '0 0 6px' }}>
        Detected: <strong>{DELIMITER_LABELS[delimiter]}</strong>-separated · {hasHeader ? 'first row is the header' : 'no header row'} ·{' '}
        {dataset.columns.length} columns
        {text.length > PREVIEW_CHARS ? ' · preview of the first rows' : ` · ${dataset.rowCount} rows`}
      </p>
      <div class="preview-table">
        <table>
          <thead>
            <tr>
              {dataset.columns.map(c => (
                <th key={c.id}>
                  <span class={`badge ${c.type}`}>{TYPE_BADGES[c.type]}</span> {c.name}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {Array.from({ length: rows }, (_, r) => (
              <tr key={r}>
                {dataset.columns.map(c => (
                  <td key={c.id}>{c.raw[r]}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {result.malformedRows > 0 && (
        <p class="callout warn" style={{ marginTop: 8 }}>
          {result.malformedRows} row(s) in the preview have an unexpected number of fields; they will be padded or widened.
        </p>
      )}
    </div>
  );
}

function OptionsRow({ options, onChange }: { options: ParseOptions; onChange: (o: ParseOptions) => void }) {
  return (
    <div class="field-row" style={{ gap: 12, marginBottom: 10, flexWrap: 'wrap' }}>
      <label class="field-row">
        <span class="field-label">Delimiter</span>
        <select
          class="select small"
          value={options.delimiter ?? 'auto'}
          onChange={e => onChange({ ...options, delimiter: (e.currentTarget.value as Delimiter | 'auto') })}
        >
          <option value="auto">Detect automatically</option>
          {(Object.keys(DELIMITER_LABELS) as Delimiter[]).map(d => (
            <option key={d} value={d}>
              {DELIMITER_LABELS[d]}
            </option>
          ))}
        </select>
      </label>
      <label class="field-row">
        <span class="field-label">Header row</span>
        <select
          class="select small"
          value={options.header ?? 'auto'}
          onChange={e => onChange({ ...options, header: e.currentTarget.value as ParseOptions['header'] })}
        >
          <option value="auto">Detect automatically</option>
          <option value="yes">First row is the header</option>
          <option value="no">No header row</option>
        </select>
      </label>
    </div>
  );
}

export function ImportDialog() {
  const info = useSelector(store, s => s.importInfo);
  const source = reimport ? getLastSource() : null;
  const [tab, setTab] = useState<ImportTab>(reimport && source && 'file' in source ? 'file' : initialTab);
  const [text, setText] = useState(reimport && source && 'text' in source ? source.text : '');
  const [file, setFile] = useState<File | null>(reimport && source && 'file' in source ? source.file : null);
  const [filePreview, setFilePreview] = useState('');
  const [options, setOptions] = useState<ParseOptions>(
    reimport && info ? info.options : { delimiter: 'auto', header: 'auto' },
  );

  useEffect(() => {
    if (!file) return;
    let cancelled = false;
    void file
      .slice(0, PREVIEW_CHARS)
      .arrayBuffer()
      .then(buffer => {
        if (!cancelled) setFilePreview(decodeBytes(new Uint8Array(buffer), file.size > PREVIEW_CHARS).text);
      });
    return () => {
      cancelled = true;
    };
  }, [file]);

  const close = () => openDialog(null);
  const canImport = tab === 'paste' ? text.trim().length > 0 : tab === 'file' ? file !== null : false;

  const doImport = () => {
    if (tab === 'paste') {
      const name = reimport && info?.source === 'sample' ? info.name : 'Pasted data';
      void importData({ text }, options, { name, source: reimport && info ? info.source : 'paste' });
    } else if (tab === 'file' && file) importFile(file, options);
  };

  return (
    <Dialog
      title={reimport ? 'Import settings' : 'Import data'}
      onClose={close}
      footer={
        <>
          <span class="privacy-note grow">
            <Icon name="lock" size={14} /> Data stays in this browser tab. Nothing is uploaded.
          </span>
          <button class="btn" onClick={close}>
            Cancel
          </button>
          {tab !== 'sample' && (
            <button class="btn primary" disabled={!canImport} onClick={doImport}>
              {reimport ? 'Re-import' : 'Import'}
            </button>
          )}
        </>
      }
    >
      <div class="panel-tabs" role="tablist" style={{ marginBottom: 12 }}>
        {(['paste', 'file', 'sample'] as ImportTab[]).map(t => (
          <button key={t} role="tab" aria-selected={tab === t} onClick={() => setTab(t)}>
            {t === 'paste' ? 'Paste' : t === 'file' ? 'Upload file' : 'Sample data'}
          </button>
        ))}
      </div>

      {tab === 'paste' && (
        <>
          <div class="field">
            <label for="import-text">Paste CSV, or cells copied from Excel, Google Sheets or a SQL results grid</label>
            <textarea
              id="import-text"
              class="input mono"
              rows={8}
              spellcheck={false}
              value={text}
              placeholder={'id,name,amount\n1,Ann,120.50\n2,Bob,99'}
              onInput={e => setText(e.currentTarget.value)}
            />
          </div>
          <OptionsRow options={options} onChange={setOptions} />
          <Preview text={text} options={options} />
        </>
      )}

      {tab === 'file' && (
        <>
          <div class="field">
            <label for="import-file">CSV, TSV or text file</label>
            <input
              id="import-file"
              type="file"
              accept=".csv,.tsv,.txt,.tab,.psv,text/csv,text/tab-separated-values,text/plain"
              onChange={e => setFile(e.currentTarget.files?.[0] ?? null)}
            />
            {file && (
              <span class="hint">
                {file.name} · {formatBytes(file.size)}
              </span>
            )}
          </div>
          <OptionsRow options={options} onChange={setOptions} />
          {file && <Preview text={filePreview} options={options} />}
          <p class="hint">Tip: you can also drop a file anywhere on the page.</p>
        </>
      )}

      {tab === 'sample' && (
        <div class="sample-grid" style={{ width: '100%' }}>
          {SAMPLES.map(sample => (
            <button key={sample.id} class="sample-card" onClick={() => importSample(sample.id)}>
              <strong>{sample.name}</strong>
              <span>{sample.description}</span>
            </button>
          ))}
        </div>
      )}

      {reimport && info && info.warnings.length > 0 && (
        <div class="callout warn" style={{ marginTop: 12 }}>
          <strong>Warnings from the last import</strong>
          <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
            {info.warnings.map((w, i) => (
              <li key={i}>{w}</li>
            ))}
          </ul>
        </div>
      )}
    </Dialog>
  );
}

export function hasData() {
  return getState().dataset !== null;
}
