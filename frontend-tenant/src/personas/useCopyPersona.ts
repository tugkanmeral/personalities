import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useSession } from '../session/SessionProvider';
import { useToast } from '../ui/Toast';
import { useIsMounted } from '../ui/useIsMounted';
import type { Persona } from './api';
import { usePersonaSaver } from './PersonasProvider';

/** Copies a package persona and opens the copy. */
export function useCopyPersona() {
  const saver = usePersonaSaver();
  const { hasPermission } = useSession();
  const { showToast } = useToast();
  const navigate = useNavigate();
  const isMountedRef = useIsMounted();
  const [copying, setCopying] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function copy({ id, name }: Persona) {
    setCopying(true);
    setError(null);
    const outcome = await saver.copy(id);
    setCopying(false);
    if (outcome?.kind === 'failed') setError(outcome.text);
    if (outcome?.kind !== 'saved') {
      const reason = outcome?.kind === 'failed' ? outcome.text : 'It was deleted in the meantime.';
      if (outcome && !isMountedRef.current) showToast({ kind: 'error', text: `Copying ${name}: ${reason}` });
      return;
    }
    const canEdit = hasPermission('personas:write');
    if (!isMountedRef.current || !canEdit) showToast({ kind: 'success', text: `${name} was copied to your workspace.` });
    if (!isMountedRef.current) return;
    const profile = `/personas/${outcome.persona.id}`;
    if (canEdit) navigate(`${profile}/edit`, { state: { isCopy: true } });
    else navigate(profile);
  }

  return { copy, copying, error };
}
