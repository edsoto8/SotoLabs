import type { ComponentChildren } from 'preact';
import { store } from '../../state/app';
import { useSelector } from '../../state/store';

/** Main workspace layout: collapsible side panel + main area. */
export function Workspace(props: { side?: ComponentChildren; children: ComponentChildren; scroll?: boolean }) {
  const open = useSelector(store, s => s.sidePanelOpen);
  const hasSide = props.side !== undefined && props.side !== null;
  return (
    <div class={`workspace${open && hasSide ? '' : ' side-closed'}`}>
      {hasSide && (
        <aside class="side-panel" aria-label="Side panel">
          {props.side}
        </aside>
      )}
      <section class="main-panel">{props.scroll ? <div class="main-scroll">{props.children}</div> : props.children}</section>
    </div>
  );
}
