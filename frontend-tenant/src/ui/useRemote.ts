import { useCallback, useEffect, useRef, useState } from 'react';
import { apiJson, errorText, isAbortError } from '@shared/client';

/** The loads of what is on screen now. */
const shown = new Set<() => void>();

/**
 * Call this after every change: its page may have been left and opened again while the change was running. The new
 * page has read the old state and would keep it.
 */
export function reloadShown() {
  for (const reload of [...shown]) reload();
}

export interface Remote<T> {
  /** null until the first successful load. A later load that fails keeps it. */
  data: T | null;
  loading: boolean;
  error: string | null;
  reload: () => void;
  /** Shows a change the server has confirmed, then calls reloadShown(). */
  update: (change: (data: T) => T) => void;
}

/** Loads one address. A newer load always replaces an older one that is still running. */
export function useRemote<T>(path: string): Remote<T> {
  const [data, setData] = useState<T | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);

  const reload = useCallback(async () => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    setLoading(true);
    setError(null);
    try {
      const loaded = await apiJson<T>(path, { signal: controller.signal });
      if (!controller.signal.aborted) setData(loaded);
    } catch (err) {
      if (!controller.signal.aborted && !isAbortError(err)) setError(errorText(err));
    } finally {
      if (controllerRef.current === controller) setLoading(false);
    }
  }, [path]);

  const update = useCallback((change: (data: T) => T) => {
    setData((prev) => prev && change(prev));
    reloadShown();
  }, []);

  useEffect(() => {
    shown.add(reload);
    void reload();
    return () => {
      shown.delete(reload);
      controllerRef.current?.abort();
    };
  }, [reload]);

  return { data, loading, error, reload, update };
}
