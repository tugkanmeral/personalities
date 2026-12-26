import type { RefObject } from 'react';
import { Banner } from '../ui/Banner';
import { Spinner } from '../ui/Spinner';
import { AnswerCard, PersonaCard } from './AnswerCard';
import { useArena } from './ArenaProvider';

export function ArenaResults({ headingRef }: { headingRef: RefObject<HTMLHeadingElement | null> }) {
  const { state } = useArena();
  const { run, error } = state;
  // Hidden while a new run goes on: if that fails, the older answers come back.
  const result = run ? null : state.result;
  const question = (run ?? result)?.question;
  if (!run && !result && error?.field !== 'run') return null;

  return (
    <section aria-labelledby="arena-answers" className="mt-10 space-y-5 border-t pt-8">
      <h2
        id="arena-answers"
        ref={headingRef}
        tabIndex={-1}
        className="scroll-mt-6 text-lg font-semibold outline-none"
      >
        Answers
      </h2>
      {error?.field === 'run' && <Banner tone="danger">{error.text}</Banner>}
      {question && <p className="whitespace-pre-wrap wrap-anywhere">{question}</p>}
      {result && (
        <p className="text-sm text-text-muted">
          There is no history for the arena. These answers disappear when you ask again, reload the page or sign out.
        </p>
      )}
      {result?.answers.every((a) => a.hasError) && <Banner tone="danger">No persona could answer.</Banner>}
      <ul className="grid items-start gap-4 lg:grid-cols-2">
        {run?.personas.map(({ id, name, avatarEmoji, summaryTagline }) => (
          <PersonaCard key={id} personaId={id} name={name} emoji={avatarEmoji} tagline={summaryTagline}>
            <p className="flex items-center gap-2 text-sm text-text-muted">
              <Spinner /> Waiting for the answer…
            </p>
          </PersonaCard>
        ))}
        {result?.answers.map((answer) => (
          <AnswerCard key={`${result.id}-${answer.personaId}`} answer={answer} />
        ))}
      </ul>
    </section>
  );
}
