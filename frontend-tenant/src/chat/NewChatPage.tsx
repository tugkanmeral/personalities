import { type MouseEvent, useEffect, useRef } from 'react';
import { RotateCw, X } from 'lucide-react';
import { useNavigate } from 'react-router';
import type { PersonaSummary } from '../personas/api';
import { NoPersonas, PersonasForbidden } from '../personas/NoPersonas';
import { PersonaPicker } from '../personas/PersonaPicker';
import { usePersonas } from '../personas/PersonasProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Button } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { Spinner } from '../ui/Spinner';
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
  return (
    <div className="flex min-h-full items-center justify-center p-6">
      {personas.status === 'ready' ? (
        <NoPersonas />
      ) : personas.status === 'forbidden' ? (
        <PersonasForbidden title="You cannot start a new chat" />
      ) : personas.status === 'error' ? (
        <EmptyState
          headingLevel={1}
          title="Could not load the personas."
          action={
            <Button icon={<RotateCw />} onClick={() => personaStore.reload()}>
              Try again
            </Button>
          }
        />
      ) : (
        <span className="text-text-muted">
          <Spinner size="md" />
        </span>
      )}
    </div>
  );
}

function NewChatForm({ personas }: { personas: PersonaSummary[] }) {
  const { state, store } = useChat();
  const { personaIds, text, starting, error } = state.newChat;
  const selected = personas.filter((p) => personaIds.includes(p.id));
  const navigate = useNavigate();
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const isMountedRef = useRef(false);

  useEffect(() => {
    isMountedRef.current = true;
    return () => {
      isMountedRef.current = false;
    };
  }, []);

  async function start() {
    const id = await store.startChat();
    // The user may have gone elsewhere meanwhile.
    if (id && isMountedRef.current) navigate(`/chat/${id}`);
  }

  function choose(ids: string[]) {
    if (!starting) store.editNewChat({ personaIds: ids });
  }

  function unselect(id: string, e: MouseEvent<HTMLButtonElement>) {
    // The button disappears, so the focus goes to the next one.
    const chip = e.currentTarget.parentElement!;
    const neighbour = (chip.nextElementSibling ?? chip.previousElementSibling)?.querySelector('button');
    (neighbour ?? searchRef.current)?.focus();
    choose(personaIds.filter((other) => other !== id));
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
        {selected.length > 0 && (
          <ul aria-label="Selected personas" className="flex max-h-28 flex-wrap gap-2 overflow-y-auto">
            {selected.map(({ id, name, avatarEmoji }) => (
              <li key={id} className="flex max-w-full items-center rounded-full border bg-surface pl-3 text-sm">
                <span aria-hidden className="mr-1.5">
                  {avatarEmoji}
                </span>
                <span className="truncate">{name}</span>
                <button
                  type="button"
                  aria-label={`Remove ${name}`}
                  onClick={(e) => unselect(id, e)}
                  className="flex size-11 shrink-0 items-center justify-center rounded-full text-text-muted hover:text-text md:size-9"
                >
                  <X aria-hidden className="size-4" />
                </button>
              </li>
            ))}
          </ul>
        )}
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
