import type { ComponentChildren } from 'preact';
import { useEffect, useLayoutEffect, useRef, useState } from 'preact/hooks';
import { Icon } from './Icon';

/** Modal dialog with focus management and Escape to close. */
export function Dialog(props: {
  title: string;
  onClose: () => void;
  children: ComponentChildren;
  footer?: ComponentChildren;
  narrow?: boolean;
  labelledBy?: string;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const titleId = useRef(`dlg-${Math.random().toString(36).slice(2)}`).current;

  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    const node = ref.current;
    const first = node?.querySelector<HTMLElement>('[autofocus], textarea, input, select, button:not(.icon-btn)');
    (first ?? node)?.focus();
    return () => previous?.focus?.();
  }, []);

  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === 'Escape') {
      e.stopPropagation();
      props.onClose();
      return;
    }
    if (e.key === 'Tab' && ref.current) {
      // Keep keyboard focus inside the dialog.
      const focusables = [...ref.current.querySelectorAll<HTMLElement>(
        'button:not(:disabled), [href], input:not(:disabled), select:not(:disabled), textarea:not(:disabled), [tabindex]:not([tabindex="-1"])',
      )].filter(el => el.offsetParent !== null);
      if (focusables.length === 0) return;
      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      if (e.shiftKey && document.activeElement === first) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && document.activeElement === last) {
        e.preventDefault();
        first.focus();
      }
    }
  };

  return (
    <div class="backdrop" onMouseDown={e => e.target === e.currentTarget && props.onClose()}>
      <div
        ref={ref}
        class={`dialog${props.narrow ? ' narrow' : ''}`}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        onKeyDown={onKeyDown}
      >
        <div class="dialog-header">
          <h2 id={titleId}>{props.title}</h2>
          <button class="icon-btn" onClick={props.onClose} aria-label="Close">
            <Icon name="x" />
          </button>
        </div>
        <div class="dialog-body">{props.children}</div>
        {props.footer && <div class="dialog-footer">{props.footer}</div>}
      </div>
    </div>
  );
}

export interface MenuItem {
  label: string;
  icon?: Parameters<typeof Icon>[0]['name'];
  onSelect?: () => void;
  disabled?: boolean;
  separator?: boolean;
  heading?: boolean;
  shortcut?: string;
}

/** Popup menu anchored to a rectangle; closes on outside click, Escape or selection. */
export function Menu(props: { anchor: { x: number; y: number }; items: MenuItem[]; onClose: () => void; label?: string }) {
  const ref = useRef<HTMLDivElement>(null);
  const [pos, setPos] = useState(props.anchor);

  useLayoutEffect(() => {
    const node = ref.current;
    if (!node) return;
    const rect = node.getBoundingClientRect();
    setPos({
      x: Math.max(4, Math.min(props.anchor.x, window.innerWidth - rect.width - 4)),
      y: Math.max(4, Math.min(props.anchor.y, window.innerHeight - rect.height - 4)),
    });
    node.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus();
  }, [props.anchor.x, props.anchor.y]);

  useEffect(() => {
    const onDown = (e: PointerEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) props.onClose();
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') props.onClose();
    };
    window.addEventListener('pointerdown', onDown, true);
    window.addEventListener('keydown', onKey, true);
    window.addEventListener('resize', props.onClose);
    return () => {
      window.removeEventListener('pointerdown', onDown, true);
      window.removeEventListener('keydown', onKey, true);
      window.removeEventListener('resize', props.onClose);
    };
  }, [props.onClose]);

  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
    e.preventDefault();
    const buttons = [...(ref.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)') ?? [])];
    const i = buttons.indexOf(document.activeElement as HTMLButtonElement);
    const next = e.key === 'ArrowDown' ? (i + 1) % buttons.length : (i - 1 + buttons.length) % buttons.length;
    buttons[next]?.focus();
  };

  return (
    <div ref={ref} class="menu" role="menu" aria-label={props.label} style={{ left: pos.x, top: pos.y }} onKeyDown={onKeyDown}>
      {props.items.map((item, i) =>
        item.separator ? (
          <hr key={i} />
        ) : item.heading ? (
          <div key={i} class="menu-label">
            {item.label}
          </div>
        ) : (
          <button
            key={i}
            role="menuitem"
            disabled={item.disabled}
            onClick={() => {
              props.onClose();
              item.onSelect?.();
            }}
          >
            {item.icon ? <Icon name={item.icon} /> : <span style={{ width: 16 }} />}
            <span style={{ flex: 1 }}>{item.label}</span>
            {item.shortcut && <span class="muted" style={{ fontSize: 11 }}>{item.shortcut}</span>}
          </button>
        ),
      )}
    </div>
  );
}

/** Tracks a menu's open state and anchor position. */
export function useMenu() {
  const [anchor, setAnchor] = useState<{ x: number; y: number } | null>(null);
  return {
    anchor,
    openAt(el: Element) {
      const rect = el.getBoundingClientRect();
      setAnchor({ x: rect.left, y: rect.bottom + 2 });
    },
    openAtPoint(x: number, y: number) {
      setAnchor({ x, y });
    },
    close: () => setAnchor(null),
  };
}

export function Spinner({ label }: { label?: string }) {
  return (
    <span class="busy" role="status">
      <span class="spinner" aria-hidden="true" />
      {label}
    </span>
  );
}
