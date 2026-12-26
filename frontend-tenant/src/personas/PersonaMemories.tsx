import { useEffect, useRef, useState } from 'react';
import { Trash2 } from 'lucide-react';
import { ApiError } from '@shared/client';
import { formatDate } from '@shared/text';
import { useSession } from '../session/SessionProvider';
import { Badge } from '../ui/Badge';
import { ConfirmDialog } from '../ui/ConfirmDialog';
import { IconButton } from '../ui/IconButton';
import { canDeleteMemory, type MemoryFact, personaApi } from './api';

interface PersonaMemoriesProps {
  personaId: string;
  name: string;
  /** Oldest first, like the server. */
  facts: MemoryFact[];
  onDeleted: (factId: string) => void;
}

export function PersonaMemories({ personaId, name, facts, onDeleted }: PersonaMemoriesProps) {
  const { user, hasPermission } = useSession();
  const [deleting, setDeleting] = useState<MemoryFact | null>(null);
  const headingRef = useRef<HTMLHeadingElement>(null);
  const listRef = useRef<HTMLUListElement>(null);
  const deletedIndexRef = useRef<number | null>(null);
  const newestFirst = [...facts].reverse();

  // Only now: closing the dialog has tried to give the focus back to a button that is gone.
  useEffect(() => {
    const index = deletedIndexRef.current;
    if (deleting || index === null) return;
    deletedIndexRef.current = null;
    const rows = [...(listRef.current?.children ?? [])];
    const next = rows.slice(index).find((row) => row.querySelector('button'));
    (next?.querySelector('button') ?? headingRef.current)?.focus();
  }, [deleting]);

  async function confirmDelete(fact: MemoryFact) {
    try {
      await personaApi.deleteFact(personaId, fact.id);
    } catch (err) {
      // Somebody else was faster.
      if (!(err instanceof ApiError && err.status === 404)) throw err;
    }
    deletedIndexRef.current = newestFirst.indexOf(fact);
    onDeleted(fact.id);
  }

  function sourceOf({ ownerUserId }: MemoryFact): string {
    if (!ownerUserId) return 'From an earlier chat';
    return ownerUserId === user!.id ? 'From your chat' : "From a teammate's chat";
  }

  return (
    <section>
      <h2 ref={headingRef} tabIndex={-1} className="font-semibold outline-none">
        What this persona remembers
      </h2>
      <div className="mt-1 mb-3 space-y-1 text-sm text-text-muted wrap-anywhere">
        <p>Picked up in chats. Everyone in your workspace can see this.</p>
        {facts.some((fact) => fact.isConfidential) && (
          <p>
            Sensitive: {name} is told not to mention this in group chats. Your teammates can still read it here, and it
            can come up in their own chats with {name}.
          </p>
        )}
      </div>
      {facts.length === 0 && (
        <p className="rounded-lg border bg-surface px-4 py-6 text-center text-sm text-text-muted shadow-card wrap-anywhere">
          Nothing yet. {name} picks things up while chatting.
        </p>
      )}
      {facts.length > 0 && (
        <ul
          ref={listRef}
          aria-label="Memories"
          className="divide-y rounded-lg border bg-surface shadow-card"
        >
          {newestFirst.map((fact) => (
            <li key={fact.id} className="flex items-start gap-3 py-3 pr-2 pl-4 text-sm">
              <div className="min-w-0 flex-1 py-1">
                <p className="wrap-anywhere">{fact.fact}</p>
                <p className="mt-1 flex flex-wrap items-center gap-2 text-text-muted">
                  {sourceOf(fact)} · {formatDate(fact.createdAtUtc)}
                  {fact.isConfidential && <Badge tone="warning">Sensitive</Badge>}
                </p>
              </div>
              {canDeleteMemory(hasPermission, user!.id, fact) && (
                <IconButton
                  label={`Delete memory: ${fact.fact.slice(0, 40)}`}
                  icon={<Trash2 />}
                  iconSize="sm"
                  onClick={() => setDeleting(fact)}
                />
              )}
            </li>
          ))}
        </ul>
      )}
      {deleting && (
        <ConfirmDialog
          title="Delete this memory?"
          confirmLabel="Delete memory"
          onConfirm={() => confirmDelete(deleting)}
          onClose={() => setDeleting(null)}
        >
          “{deleting.fact}” will be deleted for everyone in your workspace. The chat it came from does not change, so{' '}
          {name} may pick it up again.
        </ConfirmDialog>
      )}
    </section>
  );
}
