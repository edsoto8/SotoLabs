import { options } from 'preact';

/**
 * Preact 11 no longer appends "px" to numeric inline-style values (only
 * preact/compat does). The UI is written with numeric pixel values
 * (`style={{ width: 120 }}`), so this hook restores that behaviour for unit-ful
 * properties, the same way preact/compat does, without the rest of compat.
 */
const UNITLESS = /^(-|f[lo].*[^se]$|g.{5,}[^ps]$|z|o[pr]|(W.{5})?[lL]i.*(t|mp)$|an|(bo|s).{4}Im|sca|m.{6}[ds]|ta|c.*[st]$|wido|ini|asp|fill|st)/;

const previous = options.vnode;
options.vnode = vnode => {
  const props = vnode.props as { style?: unknown } | null;
  const style = props?.style;
  if (typeof vnode.type === 'string' && style && typeof style === 'object' && style.constructor === Object) {
    let copy: Record<string, unknown> | null = null;
    for (const key in style as Record<string, unknown>) {
      const value = (style as Record<string, unknown>)[key];
      if (typeof value === 'number' && !UNITLESS.test(key)) {
        copy ??= { ...(style as Record<string, unknown>) };
        copy[key] = `${value}px`;
      }
    }
    if (copy) props!.style = copy;
  }
  previous?.(vnode);
};
