import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import { manual, persona } from '../testing';
import type { Persona, PersonaBody } from './api';
import { formOf, toBody } from './form';
import { createPersonaStore } from './personaStore';
import { createPersonaSaver } from './savePersona';

const LOST = new TypeError('Failed to fetch');
const NOT_FOUND = new ApiError(404, 'Persona not found.', 'persona_not_found');
const LIMIT = new ApiError(409, 'Limit.', 'persona_limit_reached');
const READ_ONLY = new ApiError(403, 'No.', 'persona_read_only');
const INVALID = new ApiError(400, 'Server text.');
const ABORTED = new DOMException('Session ended', 'AbortError');

const LATER = '2026-02-01T00:00:00Z';
const own = (id: string, patch: Partial<Persona> = {}) => persona(id, { scope: 'tenant', isReadOnly: false, ...patch });
const stored = own('ethan');
const bodyOf = (name: string): PersonaBody => ({ ...toBody(formOf(stored), stored), name });
const input = bodyOf('Edited');
const { id: _, ...newInput } = bodyOf('New one');

function setup() {
  const api = {
    list: manual(),
    get: manual(),
    save: manual(),
    copy: manual(),
    remove: manual(),
    deleteFact: manual(),
    catalog: manual(),
  };
  const store = createPersonaStore({ api: { list: api.list.fn }, canRead: () => true });
  const saver = createPersonaSaver({
    api: {
      list: api.list.fn,
      get: api.get.fn,
      save: api.save.fn,
      copy: api.copy.fn,
      remove: api.remove.fn,
      deleteFact: api.deleteFact.fn,
      catalog: api.catalog.fn,
    },
    store,
  });
  return {
    api,
    saver,
    ids: () => store.getSnapshot().items.map((p) => p.id),
    async ready(items: Persona[] = [stored]) {
      store.reload();
      await api.list.calls[0].resolve(items);
      api.list.calls.length = 0;
    },
    update: (body: PersonaBody = input) => saver.save(body, stored.updatedAtUtc),
  };
}

describe('updating', () => {
  it('saves if nobody else did, whatever the digits of the time', async () => {
    const s = setup();
    await s.ready();
    const done = s.update();
    await s.api.get.calls[0].resolve({ ...stored, updatedAtUtc: '2026-01-01T00:00:00.0000000Z' });
    const saved = { ...stored, name: 'Edited', updatedAtUtc: LATER };
    await s.api.save.calls[0].resolve(saved);
    expect(await done).toEqual({ kind: 'saved', persona: saved });
    expect(s.api.save.calls[0].args).toEqual([input]);
  });

  it('ignores a second save while one runs', async () => {
    const s = setup();
    void s.update();
    expect(await s.update()).toBeNull();
    expect(s.api.get.calls).toHaveLength(1);
  });

  it('stops if somebody else saved, and saves on top of that version when told to', async () => {
    const s = setup();
    const current = { ...stored, name: 'Theirs', updatedAtUtc: LATER };
    const first = s.update();
    await s.api.get.calls[0].resolve(current);
    expect(await first).toEqual({ kind: 'changed', current });
    expect(s.api.save.calls).toHaveLength(0);

    void s.saver.save(input, current.updatedAtUtc);
    await s.api.get.calls[1].resolve(current);
    expect(s.api.save.calls).toHaveLength(1);
  });

  it('is gone if either request finds nothing', async () => {
    const s = setup();
    await s.ready();
    const first = s.update();
    await s.api.get.calls[0].reject(NOT_FOUND);
    expect(await first).toEqual({ kind: 'gone' });
    expect(s.ids()).toEqual([]);

    const second = s.update();
    await s.api.get.calls[1].resolve(stored);
    await s.api.save.calls[0].reject(NOT_FOUND);
    expect(await second).toEqual({ kind: 'gone' });
  });

  it('does not save if the check fails', async () => {
    const s = setup();
    const done = s.update();
    await s.api.get.calls[0].reject(new ApiError(500, 'Server text.'));
    expect(await done).toEqual({ kind: 'failed', text: 'Your changes were not saved. Server text.' });
    expect(s.api.save.calls).toHaveLength(0);
  });

  it.each([
    [READ_ONLY, 'You can no longer change this persona. Your changes were not saved.'],
    [INVALID, 'Your changes were not saved. Server text.'],
  ])('explains the refusal %s', async (error, text) => {
    const s = setup();
    const done = s.update();
    await s.api.get.calls[0].resolve(stored);
    await s.api.save.calls[0].reject(error);
    expect(await done).toEqual({ kind: 'failed', text });
  });

  it('shows nothing when the session has ended', async () => {
    const s = setup();
    const done = s.update();
    await s.api.get.calls[0].reject(ABORTED);
    expect(await done).toBeNull();
  });
});

describe('an update without an answer', () => {
  async function lose(s: ReturnType<typeof setup>, body = input) {
    const done = s.update(body);
    await s.api.get.calls.at(-1)!.resolve(stored);
    await s.api.save.calls.at(-1)!.reject(LOST);
    return { done, look: s.api.get.calls.at(-1)! };
  }

  it('is saved if the server has it', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    // The server changes these by itself.
    await look.resolve({ ...stored, name: 'Edited', updatedAtUtc: LATER, labels: ['x'], summaryTagline: 'y' });
    expect(await done).toMatchObject({ kind: 'saved' });
  });

  it('is not saved if the persona is unchanged, also when only the labels were edited', async () => {
    const s = setup();
    const { done, look } = await lose(s, { ...bodyOf(stored.name), labels: ['new'] });
    await look.resolve(stored);
    expect(await done).toMatchObject({ kind: 'failed', text: expect.stringContaining('were not saved') });
  });

  it('is a conflict if the server has something else', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.resolve({ ...stored, name: 'Theirs', updatedAtUtc: LATER });
    expect(await done).toMatchObject({ kind: 'changed' });
  });

  it('is no conflict later if the look failed too', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.reject(LOST);
    expect(await done).toEqual({
      kind: 'failed',
      text: 'The server did not answer. Your changes may have been saved or not.',
    });

    const again = s.update();
    await s.api.get.calls.at(-1)!.resolve({ ...stored, name: 'Edited', updatedAtUtc: LATER });
    expect(await again).toMatchObject({ kind: 'saved' });
    expect(s.api.save.calls).toHaveLength(1);
  });
});

describe('creating', () => {
  const created = own('created', { name: 'New one', updatedAtUtc: LATER });

  it('adds the persona to the list', async () => {
    const s = setup();
    await s.ready();
    const done = s.saver.save(newInput);
    await s.api.save.calls[0].resolve(created);
    expect(await done).toEqual({ kind: 'saved', persona: created });
    expect(s.ids()).toEqual(['created', 'ethan']);
    expect(s.api.get.calls).toHaveLength(0);
  });

  it('loads the list first if it is not known', async () => {
    const s = setup();
    const done = s.saver.save(newInput);
    expect(s.api.save.calls).toHaveLength(0);
    await s.api.list.calls[0].resolve([stored]);
    await s.api.save.calls[0].reject(LIMIT);
    expect(await done).toMatchObject({ kind: 'failed', text: expect.stringContaining('reached its limit') });
  });

  async function lose(s: ReturnType<typeof setup>) {
    await s.ready();
    const done = s.saver.save(newInput);
    await s.api.save.calls[0].reject(LOST);
    return { done, look: s.api.list.calls[0] };
  }

  it('finds the persona if only the answer got lost', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.resolve([created, stored]);
    expect(await done).toEqual({ kind: 'saved', persona: created });
  });

  it('looks again before the next attempt and finds it', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    // The same input, but not new; and new, but not the same input.
    await look.resolve([stored, own('other', { name: 'Other' })]);
    expect(await done).toEqual({
      kind: 'failed',
      text: 'The server did not answer. The persona may still have been saved.',
    });

    const again = s.saver.save(newInput);
    await s.api.list.calls[1].resolve([created, stored]);
    expect(await again).toEqual({ kind: 'saved', persona: created });
    expect(s.api.save.calls).toHaveLength(1);
  });

  it('sends once more if it is not there', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.resolve([stored]);
    await done;
    const again = s.saver.save(newInput);
    await s.api.list.calls[1].resolve([stored]);
    expect(s.api.save.calls).toHaveLength(2);
    await s.api.save.calls[1].resolve(created);
    expect(await again).toMatchObject({ kind: 'saved' });
  });

  it('sends nothing as long as it cannot look', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.reject(LOST);
    expect(await done).toMatchObject({ text: 'The server did not answer. Your changes may have been saved or not.' });
    const again = s.saver.save(newInput);
    await s.api.list.calls[1].reject(LOST);
    expect(await again).toMatchObject({ kind: 'failed' });
    expect(s.api.save.calls).toHaveLength(1);
  });

  it('updates the found persona if the input has changed since', async () => {
    const s = setup();
    const { done, look } = await lose(s);
    await look.resolve([stored]);
    await done;
    const edited = { ...newInput, name: 'Newer' };
    const again = s.saver.save(edited);
    await s.api.list.calls[1].resolve([created, stored]);
    await s.api.get.calls[0].resolve(created);
    expect(s.api.save.calls[1].args).toEqual([{ ...edited, id: 'created' }]);
    await s.api.save.calls[1].resolve({ ...created, name: 'Newer' });
    expect(await again).toMatchObject({ kind: 'saved', persona: { name: 'Newer' } });
  });
});

describe('copying', () => {
  const template = persona('lily');
  const copied = own('copy', { name: 'Lily', sourceTemplatePersonaId: 'lily', updatedAtUtc: LATER });

  it('adds the copy to the list', async () => {
    const s = setup();
    await s.ready([template]);
    const done = s.saver.copy('lily');
    await s.api.copy.calls[0].resolve(copied);
    expect(await done).toEqual({ kind: 'saved', persona: copied });
    expect(s.ids()).toEqual(['copy', 'lily']);
  });

  it.each([
    [LIMIT, { kind: 'failed', text: expect.stringContaining('reached its limit') }],
    [NOT_FOUND, { kind: 'gone' }],
    [INVALID, { kind: 'failed', text: 'Could not copy this persona. Server text.' }],
  ])('handles the refusal %s', async (error, outcome) => {
    const s = setup();
    await s.ready([template]);
    const done = s.saver.copy('lily');
    await s.api.copy.calls[0].reject(error);
    expect(await done).toEqual(outcome);
  });

  it('makes one copy although the answer got lost', async () => {
    const s = setup();
    const older = own('older', { sourceTemplatePersonaId: 'lily' });
    await s.ready([template, older]);
    const done = s.saver.copy('lily');
    await s.api.copy.calls[0].reject(LOST);
    await s.api.list.calls[0].resolve([template, older]);
    expect(await done).toMatchObject({ kind: 'failed' });

    const again = s.saver.copy('lily');
    await s.api.list.calls[1].resolve([copied, template, older]);
    expect(await again).toEqual({ kind: 'saved', persona: copied });
    expect(s.api.copy.calls).toHaveLength(1);
  });
});
