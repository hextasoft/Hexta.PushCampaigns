import { isAbortError } from '@hexta/push-campaigns-core';
import { useCallback, useEffect, useRef, useState } from 'react';

export type ResourceStatus = 'idle' | 'loading' | 'success' | 'error';

/** A value loaded from the server, with its state. */
export interface PushResource<T> {
  /** The last value loaded for the current key (kept while it reloads), or undefined. */
  data: T | undefined;
  /** The last failure (a `PushApiError` for server answers), or null. */
  error: unknown;
  status: ResourceStatus;
  isLoading: boolean;
  /** Loads the same thing again (the current value stays on screen meanwhile). */
  reload: () => void;
}

interface State<T> {
  key: string | null;
  data: T | undefined;
  error: unknown;
  status: ResourceStatus;
}

/**
 * Loads `load` whenever `key` changes (null = nothing to load), aborting the previous request. A reload keeps the
 * value; a new key starts empty. Used by every data hook of the library.
 */
export function useResource<T>(key: string | null, load: (signal: AbortSignal) => Promise<T>): PushResource<T> {
  const [state, setState] = useState<State<T>>({ key: null, data: undefined, error: null, status: 'idle' });
  const [reloads, setReloads] = useState(0);
  const loadRef = useRef(load);
  loadRef.current = load;

  useEffect(() => {
    if (key === null) {
      setState({ key: null, data: undefined, error: null, status: 'idle' });
      return;
    }
    const controller = new AbortController();
    setState((previous) =>
      previous.key === key
        ? { ...previous, status: 'loading' }
        : { key, data: undefined, error: null, status: 'loading' },
    );
    loadRef.current(controller.signal).then(
      (data) => {
        if (!controller.signal.aborted) setState({ key, data, error: null, status: 'success' });
      },
      (error: unknown) => {
        if (controller.signal.aborted || isAbortError(error)) return;
        setState((previous) => ({ key, data: previous.key === key ? previous.data : undefined, error, status: 'error' }));
      },
    );
    return () => controller.abort();
  }, [key, reloads]);

  const reload = useCallback(() => setReloads((count) => count + 1), []);
  const current = state.key === key;
  return {
    data: current ? state.data : undefined,
    error: current ? state.error : null,
    status: current ? state.status : key === null ? 'idle' : 'loading',
    isLoading: key !== null && (!current || state.status === 'loading'),
    reload,
  };
}
