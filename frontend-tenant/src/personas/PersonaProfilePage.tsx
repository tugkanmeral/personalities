import { type ReactNode, useCallback, useEffect, useRef, useState } from 'react';
import { Copy, Ellipsis, MessageSquare, Pencil, Trash2 } from 'lucide-react';
import { useNavigate, useParams } from 'react-router';
import { ApiError, errorText, isAbortError, isOutcomeUnknown } from '@shared/client';
import { canEditPersona } from '@shared/personaAccess';
import { useChat } from '../chat/ChatProvider';
import { useSession } from '../session/SessionProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Badge } from '../ui/Badge';
import { Banner } from '../ui/Banner';
import { Button } from '../ui/Button';
import { ConfirmDialog } from '../ui/ConfirmDialog';
import { EmptyState } from '../ui/EmptyState';
import { IconButton } from '../ui/IconButton';
import { Menu } from '../ui/Menu';
import { Spinner } from '../ui/Spinner';
import { useToast } from '../ui/Toast';
import { TryAgainButton } from '../ui/TryAgainButton';
import { useIsMounted } from '../ui/useIsMounted';
import { canCopyPersona, type MemoryFact, type Persona, personaApi } from './api';
import { PersonaDetails } from './PersonaDetails';
import { PersonaMemories } from './PersonaMemories';
import { PersonaNotFound } from './PersonaNotFound';
import { usePersonas } from './PersonasProvider';
import { useCopyPersona } from './useCopyPersona';

export function PersonaProfilePage() {
  const personaId = useParams().personaId!;
  return <Profile key={personaId} personaId={personaId} />;
}

type Loaded = { status: 'loading' | 'missing' } | { status: 'ready'; facts: MemoryFact[] } | { status: 'error'; text: string };

function Profile({ personaId }: { personaId: string }) {
  const { state, store } = usePersonas();
  const persona = state.items.find((p) => p.id === personaId);
  const [loaded, setLoaded] = useState<Loaded>({ status: 'loading' });
  const requestRef = useRef<AbortController | null>(null);
  usePageTitle(persona?.name ?? 'Persona');

  const load = useCallback(async () => {
    requestRef.current?.abort();
    const request = new AbortController();
    requestRef.current = request;
    setLoaded({ status: 'loading' });
    try {
      const { memoryFacts, ...full } = await personaApi.get(personaId, request.signal);
      if (request.signal.aborted) return;
      store.put(full);
      setLoaded({ status: 'ready', facts: memoryFacts });
    } catch (err) {
      if (isAbortError(err)) return;
      if (err instanceof ApiError && err.status === 404) {
        store.remove(personaId);
        setLoaded({ status: 'missing' });
      } else {
        setLoaded({ status: 'error', text: errorText(err) });
      }
    }
  }, [personaId, store]);

  useEffect(() => {
    void load();
    return () => requestRef.current?.abort();
  }, [load]);

  if (loaded.status === 'missing' || (loaded.status === 'ready' && !persona)) return <PersonaNotFound />;
  const tryAgain = <TryAgainButton onClick={load} />;
  if (!persona) {
    return (
      <div className="flex min-h-full items-center justify-center p-6 text-text-muted">
        {loaded.status === 'error' ? (
          <EmptyState headingLevel={1} title="Could not load the persona." text={loaded.text} action={tryAgain} />
        ) : (
          <Spinner size="md" />
        )}
      </div>
    );
  }
  return (
    <div className="mx-auto max-w-3xl space-y-8 px-4 py-8 md:px-8">
      <ProfileHeader persona={persona} />
      <PersonaDetails persona={persona} />
      {loaded.status === 'loading' && (
        <div className="text-text-muted">
          <Spinner size="md" />
        </div>
      )}
      {loaded.status === 'error' && (
        <Banner tone="danger" action={tryAgain}>
          Could not load what this persona remembers. {loaded.text}
        </Banner>
      )}
      {loaded.status === 'ready' && (
        <PersonaMemories
          personaId={personaId}
          name={persona.name}
          facts={loaded.facts.filter((fact) => !state.deletedFactIds.has(fact.id))}
          onDeleted={store.removeFact}
        />
      )}
    </div>
  );
}

interface Action {
  label: string;
  icon: ReactNode;
  onSelect: () => void;
  tone?: 'danger';
}

function ProfileHeader({ persona }: { persona: Persona }) {
  const { id, name, avatarEmoji, summaryTagline, labels, scope, demographics } = persona;
  const { hasPermission } = useSession();
  const { state: chat, store: chatStore } = useChat();
  const { copy, copying, error } = useCopyPersona();
  const [deleting, setDeleting] = useState(false);
  const errorRef = useRef<HTMLDivElement>(null);
  const navigate = useNavigate();
  const canEdit = canEditPersona(hasPermission, persona);
  const canCopy = canCopyPersona(hasPermission, persona);
  const showsOrigin = hasPermission('personas:write') || hasPermission('personas:clone');

  useEffect(() => {
    if (error) errorRef.current?.focus();
  }, [error]);

  function startChat() {
    if (!chat.newChat.starting) chatStore.editNewChat({ personaIds: [id] });
    navigate('/chat');
  }

  function startCopy() {
    // The buttons are disabled while copying, so they cannot keep the focus.
    document.querySelector('main')?.focus();
    void copy(persona);
  }

  const actions: Action[] = [];
  if (hasPermission('chat:use')) actions.push({ label: 'Chat', icon: <MessageSquare />, onSelect: startChat });
  if (canEdit) actions.push({ label: 'Edit', icon: <Pencil />, onSelect: () => navigate(`/personas/${id}/edit`) });
  if (canCopy) actions.push({ label: 'Copy to my workspace', icon: <Copy />, onSelect: startCopy });
  if (canEdit) {
    actions.push({ label: 'Delete', icon: <Trash2 />, onSelect: () => setDeleting(true), tone: 'danger' });
  }

  return (
    <header className="space-y-5">
      <div className="flex items-start gap-4">
        <span
          aria-hidden
          className="flex size-16 shrink-0 items-center justify-center rounded-full bg-surface-muted text-2xl"
        >
          {avatarEmoji}
        </span>
        <div className="min-w-0 flex-1">
          <h1 className="text-xl font-semibold tracking-tight wrap-anywhere">{name}</h1>
          <p className="wrap-anywhere">{summaryTagline}</p>
          <p className="mt-1 text-sm text-text-muted wrap-anywhere">
            {demographics.age} years old · {demographics.city}, {demographics.country}
          </p>
          <div className="mt-2 flex flex-wrap gap-1.5">
            {showsOrigin && scope === 'global' && <Badge tone="accent">From a package</Badge>}
            {labels.map((label) => (
              <Badge key={label} tone="neutral">
                {label}
              </Badge>
            ))}
          </div>
        </div>
      </div>

      {actions.length > 0 && (
        <div className="flex items-center gap-2">
          {actions.map(({ label, icon, onSelect }, i) => (
            <Button
              key={label}
              variant={i === 0 ? 'primary' : 'secondary'}
              icon={icon}
              disabled={copying}
              onClick={onSelect}
              className={i === 0 ? 'max-md:flex-1' : 'max-md:hidden'}
            >
              {label}
            </Button>
          ))}
          {actions.length > 1 && (
            <div className="md:hidden">
              <Menu
                label="More actions"
                items={actions.slice(1)}
                trigger={(props) => (
                  <IconButton {...props} label="More" icon={<Ellipsis />} variant="secondary" disabled={copying} />
                )}
              />
            </div>
          )}
          {copying && <Spinner label="Copying…" />}
        </div>
      )}
      {canCopy && (
        <p className="text-sm text-text-muted">
          This persona comes from a package and cannot be changed. Copy it to make your own version.
        </p>
      )}
      {error && (
        <div ref={errorRef} tabIndex={-1} className="outline-none">
          <Banner tone="danger">{error}</Banner>
        </div>
      )}
      {deleting && <DeletePersonaDialog persona={persona} onClose={() => setDeleting(false)} />}
    </header>
  );
}

function DeletePersonaDialog({ persona: { id, name }, onClose }: { persona: Persona; onClose: () => void }) {
  const { store } = usePersonas();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const isMountedRef = useIsMounted();

  async function confirmDelete() {
    try {
      await personaApi.remove(id);
    } catch (err) {
      if (isOutcomeUnknown(err)) throw new ApiError(0, 'The server did not answer. Try again.');
      if (!(err instanceof ApiError && err.code === 'persona_not_found')) throw err;
    }
    store.remove(id);
    // At once, so that this page does not flash "Persona not found".
    if (isMountedRef.current) navigate('/personas', { replace: true, flushSync: true });
    showToast({ kind: 'success', text: `${name} was deleted.` });
  }

  return (
    <ConfirmDialog
      title={`Delete ${name}?`}
      confirmLabel="Delete persona"
      onConfirm={confirmDelete}
      onClose={onClose}
    >
      {name} and everything it remembers will be deleted for everyone in your workspace. Chats with {name}, including
      group chats, can still be read but not continued. This cannot be undone.
    </ConfirmDialog>
  );
}
