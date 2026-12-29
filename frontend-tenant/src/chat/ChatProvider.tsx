import { createContext, type ReactNode, useContext, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { usePersonas } from '../personas/PersonasProvider';
import { useSession } from '../session/SessionProvider';
import { useToast } from '../ui/Toast';
import { chatApi } from './api';
import { type ChatStore, createChatStore } from './chatStore';

const ChatContext = createContext<ChatStore | null>(null);

export function useChat() {
  const store = useContext(ChatContext);
  if (!store) throw new Error('useChat must be used inside ChatProvider.');
  const state = useSyncExternalStore(store.subscribe, store.getSnapshot);
  return useMemo(() => ({ state, store }), [state, store]);
}

function wait(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(resolve, ms);
    signal.addEventListener('abort', () => {
      clearTimeout(timer);
      reject(signal.reason);
    });
  });
}

export function ChatProvider({ children }: { children: ReactNode }) {
  const { store: personas } = usePersonas();
  const { showToast } = useToast();
  const canChat = useSession().hasPermission('chat:use');
  const [store] = useState(() =>
    createChatStore({
      api: chatApi,
      personas,
      wait,
      notify: ({ tone, text }) => showToast({ kind: tone === 'info' ? 'success' : 'error', text }),
    })
  );

  useEffect(() => store.connect(), [store]);
  useEffect(() => {
    if (canChat) void store.loadList();
  }, [store, canChat]);

  return <ChatContext.Provider value={store}>{children}</ChatContext.Provider>;
}
