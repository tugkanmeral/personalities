import { ApiError, errorText, isAbortError, isOutcomeUnknown } from '@shared/client';
import { plural } from '@shared/text';
import { nameList } from '../chat/text';
import type { PersonaSummary } from '../personas/api';
import type { PersonaStore } from '../personas/personaStore';
import { withAdded } from '../ui/list';
import type { Answer, ArenaApi } from './api';

export interface ArenaState {
  selectedIds: string[];
  question: string;
  options: string[];
  /** Typed, but not added yet. */
  typedOption: string;
  run: { question: string; options: string[]; personas: PersonaSummary[] } | null;
  result: { id: number; question: string; options: string[]; answers: Answer[] } | null;
  /** By persona id. 'gone': asking again is not possible any more. */
  retries: Record<string, { status: 'running' | 'failed' | 'gone'; text?: string }>;
  error: { field: 'question' | 'options' | 'personas' | 'run'; text: string } | null;
  /** For screen readers. */
  announcement: string;
}

export type ArenaStore = ReturnType<typeof createArenaStore>;

interface Dependencies {
  api: ArenaApi;
  personas: PersonaStore;
  /** Tells the user about a finished run while another page is open. */
  notify(toast: { kind: 'success' | 'error'; text: string }): void;
}

const CONNECTION_LOST = 'The connection was lost, so the answers did not arrive. Please ask again.';

/** Outlives the page, because a run can take more than a minute. */
export function createArenaStore({ api, personas, notify }: Dependencies) {
  let state: ArenaState = {
    selectedIds: [],
    question: '',
    options: [],
    typedOption: '',
    run: null,
    result: null,
    retries: {},
    error: null,
    announcement: '',
  };
  const listeners = new Set<() => void>();
  let resultCount = 0;
  let isPageOpen = false;

  function update(patch: Partial<ArenaState>) {
    state = { ...state, ...patch };
    for (const listener of [...listeners]) listener();
  }

  /** Returns whether a run was started. */
  function ask(): boolean {
    if (state.run) return false;
    const question = state.question.trim();
    const options = withAdded(state.options, state.typedOption);
    const selected = state.selectedIds.flatMap((id) => personas.getSnapshot().items.find((p) => p.id === id) ?? []);

    const error: ArenaState['error'] = !question
      ? { field: 'question', text: 'Write a question.' }
      : options.length === 1
        ? { field: 'options', text: 'Add at least two options, or none.' }
        : selected.length === 0
          ? { field: 'personas', text: 'Choose at least one persona.' }
          : null;
    update({ options, typedOption: '', error });
    if (error) return false;

    const run = { question, options, personas: selected };
    update({ run, announcement: `Asking ${plural(selected.length, 'persona')}…` });
    void finish(run);
    return true;
  }

  async function finish({ question, options, personas: asked }: NonNullable<ArenaState['run']>) {
    let answers: Answer[];
    try {
      answers = await api.ask(asked.map((p) => p.id), question, options);
    } catch (err) {
      if (isAbortError(err)) return;
      update({ run: null, error: { field: 'run', text: failureText(err) }, announcement: '' });
      if (isPersonaGone(err)) personas.reload();
      if (!isPageOpen) notify({ kind: 'error', text: 'The arena could not get answers.' });
      return;
    }
    update({
      run: null,
      result: { id: ++resultCount, question, options, answers },
      retries: {},
      announcement: resultText(answers),
    });
    if (!isPageOpen) notify({ kind: 'success', text: 'Your answers in the arena are ready.' });
  }

  function isPersonaGone(err: unknown): boolean {
    return err instanceof ApiError && err.code === 'persona_not_found';
  }

  function failureText(err: unknown): string {
    if (isPersonaGone(err)) {
      return 'A persona you selected is no longer available. Check your selection and ask again.';
    }
    return isOutcomeUnknown(err) ? CONNECTION_LOST : `Could not get answers. ${errorText(err)}`;
  }

  function resultText(answers: Answer[]): string {
    const failed = answers.filter((a) => a.hasError).map((a) => a.personaName);
    const answered = answers.length - failed.length;
    return [
      answered > 0 && `Answers from ${plural(answered, 'persona')} are ready.`,
      failed.length > 0 && `${nameList(failed)} could not answer.`,
    ]
      .filter(Boolean)
      .join(' ');
  }

  /** Asks one persona the question of the result again, whatever the form says now. */
  async function retry(personaId: string) {
    const { result } = state;
    const failed = result?.answers.find((a) => a.personaId === personaId);
    if (!result || !failed || state.retries[personaId]?.status === 'running') return;
    const name = failed.personaName;
    const setRetry = (retry: ArenaState['retries'][string]) =>
      update({ retries: { ...state.retries, [personaId]: retry }, announcement: retry.text ?? '' });

    setRetry({ status: 'running' });
    let answer: Answer;
    try {
      [answer] = await api.ask([personaId], result.question, result.options);
    } catch (err) {
      if (isAbortError(err) || state.result?.id !== result.id) return;
      if (isPersonaGone(err)) {
        setRetry({ status: 'gone', text: `${name} is no longer available in your workspace.` });
        personas.reload();
      } else {
        const text = isOutcomeUnknown(err) ? CONNECTION_LOST : `Could not ask ${name} again. ${errorText(err)}`;
        setRetry({ status: 'failed', text });
      }
      return;
    }
    if (state.result?.id !== result.id) return;
    if (answer.hasError) {
      setRetry({ status: 'failed', text: `${name} could not answer again.` });
      return;
    }
    const { [personaId]: _, ...retries } = state.retries;
    const answers = state.result.answers.map((a) => (a.personaId === personaId ? answer : a));
    update({ result: { ...state.result, answers }, retries, announcement: `${name} answered.` });
  }

  function onPersonasChanged() {
    const { status, items } = personas.getSnapshot();
    if (status !== 'ready') return;
    const selectedIds = state.selectedIds.filter((id) => items.some((p) => p.id === id));
    if (selectedIds.length < state.selectedIds.length) update({ selectedIds });
  }

  return {
    getSnapshot: () => state,
    subscribe(listener: () => void) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    connect: () => personas.subscribe(onPersonasChanged),
    /** While the page is open, it shows the outcome itself. */
    openPage() {
      isPageOpen = true;
      return () => {
        isPageOpen = false;
      };
    },
    edit: (patch: Partial<Pick<ArenaState, 'selectedIds' | 'question' | 'options' | 'typedOption'>>) =>
      update({ ...patch, error: null }),
    ask,
    retry,
  };
}
