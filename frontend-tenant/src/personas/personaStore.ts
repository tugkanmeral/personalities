import { ApiError, errorText, isAbortError } from '@shared/client';
import type { Persona, PersonaApi } from './api';

export interface PersonaState {
  status: 'idle' | 'loading' | 'ready' | 'error' | 'forbidden';
  items: Persona[];
  /** Number of the load whose answer is shown. */
  loadNo: number;
  error?: string;
  /** Memories deleted here. A profile that was loaded before must not show them. */
  deletedFactIds: ReadonlySet<string>;
}

export type PersonaStore = ReturnType<typeof createPersonaStore>;

interface Dependencies {
  api: Pick<PersonaApi, 'list'>;
  canRead: () => boolean;
}

/** The workspace's personas, shared by all pages. */
export function createPersonaStore({ api, canRead }: Dependencies) {
  let deletedFactIds: ReadonlySet<string> = new Set();
  let state: PersonaState = { status: 'idle', items: [], loadNo: 0, deletedFactIds };
  let newestLoad = 0;
  let loading = false;
  /** The running load may have read the list before the latest change, so its answer is discarded. */
  let outdated = false;
  const listeners = new Set<() => void>();

  function set(next: Omit<PersonaState, 'deletedFactIds'>) {
    state = { ...next, deletedFactIds };
    for (const listener of [...listeners]) listener();
  }

  async function load(loadNo: number) {
    let next: Parameters<typeof set>[0];
    try {
      let items: Persona[];
      do {
        outdated = false;
        items = await api.list();
        if (loadNo !== newestLoad) return;
      } while (outdated);
      next = { status: 'ready', items, loadNo };
    } catch (err) {
      if (isAbortError(err)) return;
      if (err instanceof ApiError && err.status === 403) next = { status: 'forbidden', items: [], loadNo };
      // A failed later load keeps the list.
      else next = state.status === 'ready' ? state : { ...state, status: 'error', error: errorText(err) };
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
      if (state.status !== 'ready') set({ ...state, status: 'loading', error: undefined });
      void load(loadNo);
    }
    return loadNo;
  }

  function change(items: Persona[]) {
    outdated = true;
    set({ ...state, items });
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
    /** Adds or replaces a persona, newest first like the server. */
    put(persona: Persona) {
      const items = [persona, ...state.items.filter((p) => p.id !== persona.id)];
      change(items.sort((a, b) => Date.parse(b.updatedAtUtc) - Date.parse(a.updatedAtUtc)));
    },
    remove: (id: string) => change(state.items.filter((p) => p.id !== id)),
    removeFact(id: string) {
      deletedFactIds = new Set(deletedFactIds).add(id);
      set(state);
    },
  };
}
