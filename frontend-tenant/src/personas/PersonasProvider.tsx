import {
  createContext,
  type ReactNode,
  useContext,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react';
import { useSession } from '../session/SessionProvider';
import { personaApi } from './api';
import { createPersonaStore, type PersonaStore } from './personaStore';
import { createPersonaSaver } from './savePersona';

const PersonasContext = createContext<PersonaStore | null>(null);

export function usePersonas() {
  const store = useContext(PersonasContext);
  if (!store) throw new Error('usePersonas must be used inside PersonasProvider.');
  const state = useSyncExternalStore(store.subscribe, store.getSnapshot);
  return useMemo(() => ({ state, store }), [state, store]);
}

/** Saves and copies for the page that uses it. */
export function usePersonaSaver() {
  const { store } = usePersonas();
  return useState(() => createPersonaSaver({ api: personaApi, store }))[0];
}

export function PersonasProvider({ children }: { children: ReactNode }) {
  const canRead = useSession().hasPermission('personas:read');
  const canReadRef = useRef(canRead);
  // A layout effect, so that the pages' effects already see the new value.
  useLayoutEffect(() => {
    canReadRef.current = canRead;
  }, [canRead]);

  const [store] = useState(() => createPersonaStore({ api: personaApi, canRead: () => canReadRef.current }));
  return <PersonasContext.Provider value={store}>{children}</PersonasContext.Provider>;
}
