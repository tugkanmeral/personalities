import { useEffect, useRef } from 'react';
import { flushSync } from 'react-dom';
import { PersonasUnavailable } from '../personas/NoPersonas';
import { usePersonas } from '../personas/PersonasProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { ArenaForm } from './ArenaForm';
import { useArena } from './ArenaProvider';
import { ArenaResults } from './ArenaResults';

export function ArenaPage() {
  usePageTitle('Arena');
  const { state, store } = useArena();
  const { state: personas, store: personaStore } = usePersonas();
  const resultsRef = useRef<HTMLHeadingElement>(null);

  useEffect(() => store.openPage(), [store]);
  useEffect(() => personaStore.refresh(), [personaStore]);

  if (personas.status !== 'ready' || personas.items.length === 0) {
    return <PersonasUnavailable forbiddenTitle="You cannot use the arena" />;
  }

  /** Returns whether the question was sent. The button is disabled then, so the focus moves to the results. */
  function ask(): boolean {
    const started = flushSync(() => store.ask());
    if (started) {
      resultsRef.current?.focus({ preventScroll: true });
      resultsRef.current?.scrollIntoView({ block: 'start' });
    }
    return started;
  }

  return (
    <div className="mx-auto max-w-4xl px-4 py-8 md:px-8">
      <h1 className="text-xl font-semibold tracking-tight">Arena</h1>
      <p className="mt-1 mb-8 text-text-muted">Ask several personas the same question and compare their answers.</p>
      <ArenaForm personas={personas.items} onAsk={ask} />
      <ArenaResults headingRef={resultsRef} />
      <div aria-live="polite" className="sr-only">
        {state.announcement}
      </div>
    </div>
  );
}
