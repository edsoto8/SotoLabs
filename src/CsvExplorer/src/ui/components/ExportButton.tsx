import { EXPORT_FORMATS } from '../../core/export';
import type { Dataset } from '../../core/types';
import { getState } from '../../state/app';
import { exportTo } from '../util';
import { Icon } from './Icon';
import { Menu, useMenu } from './Overlay';

/** "Export ▾" button for derived results (group by, pivot, SQL). */
export function ExportButton(props: {
  getDataset: () => Dataset | null;
  getRows?: () => ArrayLike<number> | undefined;
  baseName: string;
  disabled?: boolean;
}) {
  const menu = useMenu();
  const run = (format: (typeof EXPORT_FORMATS)[number]['format'] | 'clipboard') => {
    const dataset = props.getDataset();
    if (!dataset) return;
    exportTo(dataset, format, { rows: props.getRows?.(), safe: getState().safeExport }, props.baseName);
  };
  return (
    <>
      <button class="btn small" disabled={props.disabled} onClick={e => menu.openAt(e.currentTarget)} aria-haspopup="menu">
        <Icon name="download" size={14} /> Export <Icon name="chevronDown" size={12} />
      </button>
      {menu.anchor && (
        <Menu
          anchor={menu.anchor}
          onClose={menu.close}
          label="Export"
          items={[
            ...EXPORT_FORMATS.map(f => ({ label: `Download ${f.label}`, icon: 'download' as const, onSelect: () => run(f.format) })),
            { label: '', separator: true },
            { label: 'Copy to clipboard', icon: 'copy', onSelect: () => run('clipboard') },
          ]}
        />
      )}
    </>
  );
}
