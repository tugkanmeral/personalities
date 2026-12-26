import { useEffect, useRef } from 'react';
import { useNavigate } from 'react-router';
import type { PersonaSummary } from '../personas/api';
import { PersonasUnavailable } from '../personas/NoPersonas';
import { PersonaPicker } from '../personas/PersonaPicker';
import { usePersonas } from '../personas/PersonasProvider';
import { SelectedPersonas } from '../personas/SelectedPersonas';
import { usePageTitle } from '../shell/usePageTitle';
import { useIsMounted } from '../ui/useIsMounted';
import { useChat } from './ChatProvider';
import { Composer } from './Composer';
import { MemoryNote } from './MemoryNote';

export function NewChatPage() {
  usePageTitle('New chat');
  const { store } = useChat();
  const { state: personas, store: personaStore } = usePersonas();

  useEffect(() => {
    void store.loadList();
    personaStore.refresh();
  }, [store, personaStore]);

  if (personas.status === 'ready' && personas.items.length > 0) return <NewChatForm personas={personas.items} />;
  return <PersonasUnavailable forbiddenTitle="You cannot start a new chat" />;
}

function NewChatForm({ personas }: { personas: PersonaSummary[] }) {
  const { state, store } = useChat();
  const { personaIds, text, starting, error } = state.newChat;
  const selected = personas.filter((p) => personaIds.includes(p.id));
  const navigate = useNavigate();
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const isMountedRef = useIsMounted();

  async function start() {
    const id = await store.startChat();
    // The user may have gone elsewhere meanwhile.
    if (id && isMountedRef.current) navigate(`/chat/${id}`);
  }

  function choose(ids: string[]) {
    if (!starting) store.editNewChat({ personaIds: ids });
  }

  return (
    <div className="flex h-full flex-col">
      <div className="min-h-0 flex-1 overflow-y-auto">
        <div className="mx-auto max-w-3xl px-4 pt-8 pb-6 md:px-6 md:pt-16">
          <h1 className="mb-6 text-center text-2xl font-semibold tracking-tight text-balance md:mb-8">
            Who do you want to talk to?
          </h1>
          <PersonaPicker
            personas={personas}
            selectedIds={personaIds}
            onChange={choose}
            searchRef={searchRef}
          />
        </div>
      </div>
      <div className="mx-auto w-full max-w-3xl shrink-0 space-y-3 px-4 pt-3 pb-4 md:px-6 md:pb-6">
        <SelectedPersonas
          personas={selected}
          onRemove={(id) => choose(personaIds.filter((other) => other !== id))}
          fallbackRef={searchRef}
        />
        {selected.length > 1 && (
          <p className="text-sm text-text-muted short:hidden">
            Personas in a group answer one after another, so large groups take longer.
          </p>
        )}
        {error && (
          <p role="alert" className="text-sm text-danger">
            {error}
          </p>
        )}
        <Composer
          label="Write your first message"
          value={text}
          onChange={(value) => store.editNewChat({ text: value })}
          onSend={start}
          readOnly={starting}
          busyLabel={starting ? 'Starting…' : undefined}
          textareaRef={textareaRef}
        />
        <div className="short:hidden">
          <MemoryNote />
        </div>
      </div>
    </div>
  );
}
