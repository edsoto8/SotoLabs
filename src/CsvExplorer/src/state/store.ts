import { useEffect, useRef, useState } from 'preact/hooks';

/** Minimal observable store: get / set / subscribe, plus a selector hook for components. */

type Listener = () => void;

export interface Store<S> {
  get(): S;
  set(update: Partial<S> | ((state: S) => Partial<S>)): void;
  subscribe(listener: Listener): () => void;
}

export function createStore<S extends object>(initial: S): Store<S> {
  let state = initial;
  const listeners = new Set<Listener>();
  return {
    get: () => state,
    set(update) {
      const patch = typeof update === 'function' ? update(state) : update;
      state = { ...state, ...patch };
      for (const listener of [...listeners]) listener();
    },
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
  };
}

/** Re-renders the component when the selected slice of state changes (by identity). */
export function useSelector<S extends object, T>(store: Store<S>, selector: (state: S) => T): T {
  const [value, setValue] = useState(() => selector(store.get()));
  const selectorRef = useRef(selector);
  selectorRef.current = selector;
  const valueRef = useRef(value);
  valueRef.current = value;

  useEffect(() => {
    const check = () => {
      const next = selectorRef.current(store.get());
      if (!Object.is(next, valueRef.current)) {
        valueRef.current = next;
        setValue(() => next);
      }
    };
    check();
    return store.subscribe(check);
  }, [store]);

  return value;
}
