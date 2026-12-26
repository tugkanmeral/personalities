import { ApiError, isAbortError } from '@shared/client';
import type { PersonaApi, PersonaSummary } from './api';

export interface PersonaState {
  status: 'idle' | 'loading' | 'ready' | 'error' | 'forbidden';
  items: PersonaSummary[];
  /** Number of the load whose answer is shown. */
  loadNo: number;
}

export type PersonaStore = ReturnType<typeof createPersonaStore>;

/** The workspace's personas, shared by all pages. */
export function createPersonaStore({ api, canRead }: { api: PersonaApi; canRead: () => boolean }) {
  let state: PersonaState = { status: 'idle', items: [], loadNo: 0 };
  let newestLoad = 0;
  let loading = false;
  const listeners = new Set<() => void>();

  function set(next: PersonaState) {
    state = next;
    for (const listener of [...listeners]) listener();
  }

  async function load(loadNo: number) {
    let next: PersonaState;
    try {
      next = { status: 'ready', items: await api.list(), loadNo };
    } catch (err) {
      if (isAbortError(err)) return;
      if (err instanceof ApiError && err.status === 403) next = { status: 'forbidden', items: [], loadNo };
      // A failed later load keeps the list.
      else next = state.status === 'ready' ? state : { ...state, status: 'error' };
    }
    if (loadNo !== newestLoad) return;
    loading = false;
    set(next);
  }

  /** Always starts a load and returns its number. Only the answer of the newest load counts. */
  function reload(): number {
    const loadNo = ++newestLoad;
    loading = canRead();
    if (!loading) set({ status: 'forbidden', items: [], loadNo });
    else {
      if (state.status !== 'ready') set({ ...state, status: 'loading' });
      void load(loadNo);
    }
    return loadNo;
  }

  return {
    getSnapshot: () => state,
    subscribe(listener: () => void) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    reload,
    refresh() {
      if (!loading) reload();
    },
  };
}
