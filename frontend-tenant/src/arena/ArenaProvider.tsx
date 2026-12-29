import { createContext, type ReactNode, useContext, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { usePersonas } from '../personas/PersonasProvider';
import { useToast } from '../ui/Toast';
import { arenaApi } from './api';
import { type ArenaStore, createArenaStore } from './arenaStore';

const ArenaContext = createContext<ArenaStore | null>(null);

export function useArena() {
  const store = useContext(ArenaContext);
  if (!store) throw new Error('useArena must be used inside ArenaProvider.');
  const state = useSyncExternalStore(store.subscribe, store.getSnapshot);
  return useMemo(() => ({ state, store }), [state, store]);
}

export function ArenaProvider({ children }: { children: ReactNode }) {
  const { store: personas } = usePersonas();
  const { showToast } = useToast();
  const [store] = useState(() => createArenaStore({ api: arenaApi, personas, notify: showToast }));
  useEffect(() => store.connect(), [store]);
  return <ArenaContext.Provider value={store}>{children}</ArenaContext.Provider>;
}
