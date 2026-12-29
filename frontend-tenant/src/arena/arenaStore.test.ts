import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '@shared/client';
import { createPersonaStore } from '../personas/personaStore';
import { manual, persona } from '../testing';
import type { Answer } from './api';
import { createArenaStore } from './arenaStore';

const LOST = new TypeError('Failed to fetch');
const GONE = new ApiError(404, 'Persona not found.', 'persona_not_found');
const ABORTED = new DOMException('Session ended', 'AbortError');

const answer = (personaId: string, text = 'Hello', hasError = false): Answer => ({
  personaId,
  personaName: persona(personaId).name,
  avatarEmoji: '🙂',
  summaryTagline: '',
  answer: text,
  preferenceRanking: [],
  innerMonologue: '',
  triggeredFactors: [],
  hasError,
});
const failedAnswer = (personaId: string) => answer(personaId, '[technical]', true);

async function setup() {
  const listPersonas = manual();
  const askApi = manual();
  const notify = vi.fn();
  const personas = createPersonaStore({ api: { list: listPersonas.fn }, canRead: () => true });
  const store = createArenaStore({ api: { ask: askApi.fn }, personas, notify });
  store.connect();
  const closePage = store.openPage();
  personas.reload();
  await listPersonas.calls[0].resolve([persona('ethan'), persona('lily'), persona('arthur')]);
  store.edit({ question: ' Why? ', selectedIds: ['lily', 'ethan'] });
  return {
    store,
    personas,
    listPersonas,
    calls: askApi.calls,
    notify,
    closePage,
    get state() {
      return store.getSnapshot();
    },
    async askAndGet(answers: Answer[]) {
      store.ask();
      await askApi.calls.at(-1)!.resolve(answers);
    },
  };
}

describe('asking', () => {
  it.each([
    [{ question: ' ' }, 'question', 'Write a question.'],
    [{ selectedIds: [] }, 'personas', 'Choose at least one persona.'],
    [{ options: ['Tea'] }, 'options', 'Add at least two options, or none.'],
    [{ typedOption: 'Tea' }, 'options', 'Add at least two options, or none.'],
  ])('checks %o', async (patch, field, text) => {
    const s = await setup();
    s.store.edit(patch);
    expect(s.store.ask()).toBe(false);
    expect(s.state.error).toEqual({ field, text });
    expect(s.calls).toHaveLength(0);
  });

  it('sends the trimmed question, the order of the selection and the option that is only typed', async () => {
    const s = await setup();
    s.store.edit({ options: ['Tea'], typedOption: ' Coffee ' });
    expect(s.store.ask()).toBe(true);
    expect(s.calls[0].args).toEqual([['lily', 'ethan'], 'Why?', ['Tea', 'Coffee']]);
    expect(s.state).toMatchObject({ options: ['Tea', 'Coffee'], typedOption: '' });
    await s.calls[0].resolve([answer('lily'), answer('ethan')]);
    expect(s.state.run).toBeNull();
    expect(s.state.result?.answers.map((a) => a.personaId)).toEqual(['lily', 'ethan']);
    expect(s.notify).not.toHaveBeenCalled();
  });

  it('runs once at a time', async () => {
    const s = await setup();
    s.store.ask();
    expect(s.store.ask()).toBe(false);
    expect(s.calls).toHaveLength(1);
  });

  it.each([
    [LOST, 'The connection was lost, so the answers did not arrive. Please ask again.'],
    [new ApiError(400, 'Server text.'), 'Could not get answers. Server text.'],
  ])('brings the old answers back after %s', async (error, text) => {
    const s = await setup();
    await s.askAndGet([answer('lily'), answer('ethan')]);
    const before = s.state.result;
    s.store.ask();
    await s.calls[1].reject(error);
    expect(s.state).toMatchObject({ run: null, error: { field: 'run', text }, question: ' Why? ' });
    expect(s.state.result).toBe(before);
  });

  it('drops a persona from the selection that is gone', async () => {
    const s = await setup();
    s.store.ask();
    await s.calls[0].reject(GONE);
    await s.listPersonas.calls[1].resolve([persona('ethan')]);
    expect(s.state.selectedIds).toEqual(['ethan']);
    expect(s.state.error?.text).toMatch('no longer available');
  });

  it('still shows the answer of a persona that was removed meanwhile', async () => {
    const s = await setup();
    s.store.ask();
    s.personas.remove('lily');
    expect(s.state.selectedIds).toEqual(['ethan']);
    await s.calls[0].resolve([answer('lily'), answer('ethan')]);
    expect(s.state.result?.answers).toHaveLength(2);
  });

  it('tells the user about the outcome only if the page is closed', async () => {
    const s = await setup();
    s.closePage();
    await s.askAndGet([answer('lily'), answer('ethan')]);
    expect(s.notify).toHaveBeenLastCalledWith({ kind: 'success', text: 'Your answers in the arena are ready.' });
    s.store.ask();
    await s.calls[1].reject(LOST);
    expect(s.notify).toHaveBeenLastCalledWith({ kind: 'error', text: 'The arena could not get answers.' });
  });

  it('shows nothing when the session has ended', async () => {
    const s = await setup();
    s.closePage();
    s.store.ask();
    await s.calls[0].reject(ABORTED);
    expect(s.state.error).toBeNull();
    expect(s.notify).not.toHaveBeenCalled();
  });
});

describe('asking one persona again', () => {
  async function setupFailed() {
    const s = await setup();
    s.store.edit({ options: ['Tea', 'Coffee'] });
    await s.askAndGet([failedAnswer('lily'), failedAnswer('ethan')]);
    return s;
  }

  it('sends the question of the result and replaces only its card', async () => {
    const s = await setupFailed();
    s.store.edit({ question: 'Another question', options: [] });
    void s.store.retry('lily');
    void s.store.retry('lily');
    expect(s.calls).toHaveLength(2);
    expect(s.calls[1].args).toEqual([['lily'], 'Why?', ['Tea', 'Coffee']]);
    await s.calls[1].resolve([answer('lily', 'Now')]);
    expect(s.state.result?.answers).toEqual([answer('lily', 'Now'), failedAnswer('ethan')]);
    expect(s.state.retries).toEqual({});
    expect(s.state.announcement).toBe('Lily answered.');
  });

  it.each([
    [LOST, 'failed', 'The connection was lost, so the answers did not arrive. Please ask again.'],
    [new ApiError(400, 'Server text.'), 'failed', 'Could not ask Lily again. Server text.'],
    [GONE, 'gone', 'Lily is no longer available in your workspace.'],
  ])('explains %s in the card', async (error, status, text) => {
    const s = await setupFailed();
    void s.store.retry('lily');
    await s.calls[1].reject(error);
    expect(s.state.retries).toEqual({ lily: { status, text } });
    expect(s.listPersonas.calls).toHaveLength(status === 'gone' ? 2 : 1);
  });

  it('can fail again', async () => {
    const s = await setupFailed();
    void s.store.retry('lily');
    await s.calls[1].resolve([failedAnswer('lily')]);
    expect(s.state.retries.lily.text).toBe('Lily could not answer again.');
  });

  it('works for two at once', async () => {
    const s = await setupFailed();
    void s.store.retry('lily');
    void s.store.retry('ethan');
    await s.calls[2].resolve([answer('ethan', 'E')]);
    expect(s.state.retries).toEqual({ lily: { status: 'running' } });
    await s.calls[1].resolve([answer('lily', 'L')]);
    expect(s.state.result?.answers.map((a) => a.answer)).toEqual(['L', 'E']);
  });

  it('is ignored if there is a new result by then', async () => {
    const s = await setupFailed();
    void s.store.retry('lily');
    await s.askAndGet([answer('lily', 'New'), answer('ethan', 'New')]);
    await s.calls[1].resolve([answer('lily', 'Late')]);
    expect(s.state.result?.answers[0].answer).toBe('New');
    expect(s.state.retries).toEqual({});
  });
});
