import { openDialog, setPageSize, setSafeExport, setTheme, store, type ThemeSetting } from '../../state/app';
import { useSelector } from '../../state/store';
import { Dialog } from '../components/Overlay';
import { modKey } from '../util';

export const PAGE_SIZES = [0, 100, 500, 1000, 5000];

export function SettingsDialog() {
  const theme = useSelector(store, s => s.theme);
  const pageSize = useSelector(store, s => s.pageSize);
  const safeExport = useSelector(store, s => s.safeExport);

  return (
    <Dialog title="Settings" narrow onClose={() => openDialog(null)} footer={<button class="btn primary" onClick={() => openDialog(null)}>Done</button>}>
      <div class="field">
        <span class="field-label">Theme</span>
        <div class="segmented" role="group" aria-label="Theme">
          {(['system', 'light', 'dark'] as ThemeSetting[]).map(t => (
            <button key={t} aria-pressed={theme === t} onClick={() => setTheme(t)}>
              {t === 'system' ? 'System' : t === 'light' ? 'Light' : 'Dark'}
            </button>
          ))}
        </div>
      </div>
      <div class="field">
        <label for="settings-page-size">Rows per page in the data grid</label>
        <select id="settings-page-size" class="select" value={pageSize} onChange={e => setPageSize(Number(e.currentTarget.value))}>
          {PAGE_SIZES.map(n => (
            <option key={n} value={n}>
              {n === 0 ? 'All rows (virtual scrolling)' : n.toLocaleString('en-US')}
            </option>
          ))}
        </select>
      </div>
      <label class="checkbox">
        <input type="checkbox" checked={safeExport} onChange={e => setSafeExport(e.currentTarget.checked)} />
        Spreadsheet-safe exports by default
      </label>
      <div class="callout" style={{ marginTop: 14 }}>
        <strong>Privacy.</strong> Everything runs in your browser. Data is never uploaded, logged or saved; closing the tab discards it. Only these settings are stored, in this browser's local storage.
      </div>
    </Dialog>
  );
}

const SHORTCUTS: [string, string][] = [
  [`${modKey}+V`, 'Paste data (when no text field has focus)'],
  [`${modKey}+O`, 'Upload a file'],
  [`${modKey}+Z / ${modKey}+Shift+Z`, 'Undo / redo a transformation'],
  [`${modKey}+Y`, 'Redo a transformation'],
  [`${modKey}+E`, 'Export'],
  [`${modKey}+F`, 'Search the data grid'],
  [`${modKey}+B`, 'Show or hide the side panel'],
  ['Alt+1 … Alt+7', 'Switch workspace tab'],
  [`${modKey}+Enter`, 'Run the SQL query'],
  ['Arrow keys, Page Up/Down, Home/End', 'Move around the grid'],
  ['Shift + arrows / click', 'Extend the cell selection'],
  [`${modKey}+A, ${modKey}+C`, 'Select all cells, copy selection'],
  ['Shift+Space', 'Select / unselect the focused row'],
  ['Enter / double-click a cell', 'Open the row in record view'],
  ['↑ ↓, Page Up/Down (in record view)', 'Previous / next record'],
  ['Click / Shift+click header', 'Sort / add to multi-column sort'],
  ['Drag header, drag header edge', 'Move column, resize column'],
  ['?', 'Show these shortcuts'],
];

export function ShortcutsDialog() {
  return (
    <Dialog title="Keyboard shortcuts" narrow onClose={() => openDialog(null)}>
      <table class="shortcut-table">
        <tbody>
          {SHORTCUTS.map(([keys, what]) => (
            <tr key={keys}>
              <td>
                <kbd>{keys}</kbd>
              </td>
              <td>{what}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </Dialog>
  );
}
