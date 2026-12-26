import { type ReactNode, type RefObject, useEffect, useId, useRef, useState } from 'react';
import { ChevronDown, RotateCw } from 'lucide-react';
import { Link } from 'react-router';
import { Avatar } from '../chat/MessageItem';
import { usePersonas } from '../personas/PersonasProvider';
import { useSession } from '../session/SessionProvider';
import { Badge } from '../ui/Badge';
import { Button } from '../ui/Button';
import { Spinner } from '../ui/Spinner';
import type { Answer } from './api';
import { useArena } from './ArenaProvider';

interface PersonaCardProps {
  personaId: string;
  name: string;
  emoji: string;
  tagline: string;
  nameRef?: RefObject<HTMLHeadingElement | null>;
  children: ReactNode;
}

/** The frame of an answer, also while it is on its way. */
export function PersonaCard({ personaId, name, emoji, tagline, nameRef, children }: PersonaCardProps) {
  const { state } = usePersonas();
  const { hasPermission } = useSession();
  const hasProfile = hasPermission('personas:read') && state.items.some((p) => p.id === personaId);
  return (
    <li className="min-w-0 rounded-lg border bg-surface p-5 shadow-card">
      <div className="relative mb-4 flex min-h-11 items-center gap-3">
        <Avatar emoji={emoji} />
        <div className="min-w-0">
          <h3 ref={nameRef} tabIndex={-1} className="truncate font-semibold outline-none">
            {hasProfile ? (
              // The link covers the picture and the tagline as well.
              <Link to={`/personas/${personaId}`} className="after:absolute after:inset-0 hover:underline">
                {name}
              </Link>
            ) : (
              name
            )}
          </h3>
          <p className="truncate text-sm text-text-muted">{tagline}</p>
        </div>
      </div>
      {children}
    </li>
  );
}

export function AnswerCard({ answer }: { answer: Answer }) {
  const { personaId, personaName, preferenceRanking } = answer;
  const { state, store } = useArena();
  const retry = state.retries[personaId];
  const nameRef = useRef<HTMLHeadingElement>(null);

  // "Try again" is gone when the answer has arrived, or when asking again is not possible.
  const isRetrying = retry?.status === 'running';
  const wasRetryingRef = useRef(false);
  useEffect(() => {
    if (wasRetryingRef.current && document.activeElement === document.body) nameRef.current?.focus();
    wasRetryingRef.current = isRetrying;
  }, [isRetrying]);

  return (
    <PersonaCard
      personaId={personaId}
      name={personaName}
      emoji={answer.avatarEmoji}
      tagline={answer.summaryTagline}
      nameRef={nameRef}
    >
      {answer.hasError ? (
        <div className="space-y-3">
          <p className="text-sm text-danger wrap-anywhere">{retry?.text ?? `${personaName} could not answer.`}</p>
          {retry?.status !== 'gone' && (
            // Not disabled while asking, because that would take the focus away.
            <Button
              icon={isRetrying ? <Spinner /> : <RotateCw />}
              aria-busy={isRetrying}
              onClick={() => store.retry(personaId)}
            >
              {isRetrying ? 'Asking…' : 'Try again'}
            </Button>
          )}
        </div>
      ) : (
        <div className="space-y-4">
          <p className="whitespace-pre-wrap wrap-anywhere">{answer.answer}</p>
          {preferenceRanking.length > 0 && (
            <div>
              <h4 className="mb-1.5 text-sm font-medium">Ranking</h4>
              <ol className="list-inside list-decimal space-y-1 text-sm marker:text-text-muted">
                {preferenceRanking.map((option, i) => (
                  <li key={i} className="wrap-anywhere">
                    {option}
                  </li>
                ))}
              </ol>
            </div>
          )}
          <Reasoning answer={answer} />
        </div>
      )}
    </PersonaCard>
  );
}

function Reasoning({ answer: { personaName, innerMonologue, triggeredFactors } }: { answer: Answer }) {
  const [open, setOpen] = useState(false);
  const contentId = useId();
  if (!innerMonologue && triggeredFactors.length === 0) return null;

  return (
    <div>
      <Button
        variant="ghost"
        size="sm"
        aria-expanded={open}
        aria-controls={open ? contentId : undefined}
        icon={<ChevronDown className={`transition-transform ${open ? 'rotate-180' : ''}`} />}
        onClick={() => setOpen(!open)}
        className="-ml-3 text-text-muted"
      >
        {open ? 'Hide reasoning' : 'Show reasoning'}
      </Button>
      {open && (
        <div id={contentId} className="mt-2 space-y-4 border-l-2 pl-4 text-sm">
          {innerMonologue && (
            <div>
              <h4 className="mb-1 font-medium wrap-anywhere">What {personaName} was thinking</h4>
              <p className="whitespace-pre-wrap wrap-anywhere">{innerMonologue}</p>
            </div>
          )}
          {triggeredFactors.length > 0 && (
            <div>
              <h4 className="mb-1.5 font-medium">What influenced the answer</h4>
              <ul className="flex flex-wrap gap-1.5">
                {triggeredFactors.map((factor, i) => (
                  <li key={i} className="max-w-full">
                    <Badge tone="neutral">{factor}</Badge>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>
      )}
    </div>
  );
}
