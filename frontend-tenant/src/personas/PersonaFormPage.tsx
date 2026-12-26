import { useEffect, useState } from 'react';
import { Copy, Lock } from 'lucide-react';
import { Link, useLocation, useParams } from 'react-router';
import { ApiError, errorText, isAbortError } from '@shared/client';
import { canEditPersona } from '@shared/personaAccess';
import type { FactorCatalog } from '@shared/types';
import { useSession } from '../session/SessionProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Banner } from '../ui/Banner';
import { Button, buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { Spinner } from '../ui/Spinner';
import { TryAgainButton } from '../ui/TryAgainButton';
import { canCopyPersona, type Persona, personaApi } from './api';
import { PersonaEditor } from './PersonaEditor';
import { PersonaNotFound } from './PersonaNotFound';
import { usePersonas } from './PersonasProvider';
import { useCopyPersona } from './useCopyPersona';

/** Creates a persona, or edits the one in the address. */
export function PersonaFormPage() {
  const { personaId } = useParams();
  // The key keeps the input of one persona away from the next.
  return <FormLoader key={personaId ?? ''} personaId={personaId} />;
}

type Loaded =
  | { status: 'loading' }
  | { status: 'missing' }
  | { status: 'error'; text: string }
  | { status: 'ready'; persona: Persona | null; catalog: FactorCatalog };

function FormLoader({ personaId }: { personaId?: string }) {
  const { store } = usePersonas();
  const { hasPermission } = useSession();
  const isCopy = useLocation().state?.isCopy === true;
  const [loaded, setLoaded] = useState<Loaded>({ status: 'loading' });
  usePageTitle(personaId ? 'Edit persona' : 'New persona');

  useEffect(() => {
    if (loaded.status !== 'loading') return;
    const request = new AbortController();
    const persona = personaId ? personaApi.get(personaId, request.signal) : null;
    Promise.all([persona, personaApi.catalog(request.signal)]).then(
      ([persona, catalog]) => setLoaded({ status: 'ready', persona, catalog }),
      (err) => {
        if (isAbortError(err)) return;
        if (err instanceof ApiError && err.code === 'persona_not_found') {
          store.remove(personaId!);
          setLoaded({ status: 'missing' });
        } else {
          setLoaded({ status: 'error', text: errorText(err) });
        }
      }
    );
    return () => request.abort();
  }, [loaded.status, personaId, store]);

  if (loaded.status === 'missing') return <PersonaNotFound />;
  if (loaded.status !== 'ready') {
    return (
      <div className="flex min-h-full items-center justify-center p-6 text-text-muted">
        {loaded.status === 'loading' ? (
          <Spinner size="md" />
        ) : (
          <EmptyState
            headingLevel={1}
            title="Could not load the form."
            text={loaded.text}
            action={<TryAgainButton onClick={() => setLoaded({ status: 'loading' })} />}
          />
        )}
      </div>
    );
  }
  const { persona, catalog } = loaded;
  if (persona && !canEditPersona(hasPermission, persona)) return <NotEditable persona={persona} />;
  return <PersonaEditor stored={persona} catalog={catalog} isCopy={isCopy} />;
}

function NotEditable({ persona }: { persona: Persona }) {
  const { hasPermission } = useSession();
  const { copy, copying, error } = useCopyPersona();
  const canCopy = canCopyPersona(hasPermission, persona);
  return (
    <div className="flex min-h-full flex-col items-center justify-center gap-4 p-6">
      <EmptyState
        headingLevel={1}
        icon={<Lock />}
        title="This persona cannot be edited"
        text={`This persona comes from a package and cannot be changed.${canCopy ? ' Copy it to make your own version.' : ''}`}
        action={
          <div className="flex flex-wrap justify-center gap-2">
            {canCopy && (
              <Button variant="primary" icon={<Copy />} loading={copying} onClick={() => copy(persona)}>
                Copy to my workspace
              </Button>
            )}
            <Link to={`/personas/${persona.id}`} className={buttonClass()}>
              Go to the profile
            </Link>
          </div>
        }
      />
      {error && <Banner tone="danger">{error}</Banner>}
    </div>
  );
}
