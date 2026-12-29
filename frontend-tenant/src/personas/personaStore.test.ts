import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import { setup } from '../chat/testing';
import { persona } from '../testing';

const names = (s: ReturnType<typeof setup>) => s.personaStore.getSnapshot().items.map((p) => p.id);

describe('personaStore', () => {
  it('shows only the answer of the newest load', async () => {
    const s = setup();
    s.personaStore.reload();
    const second = s.personaStore.reload();
    await s.listPersonas.calls[1].resolve([persona('lily')]);
    await s.listPersonas.calls[0].resolve([persona('ethan')]);
    expect(names(s)).toEqual(['lily']);
    expect(s.personaStore.getSnapshot().loadNo).toBe(second);
  });

  it('refresh does nothing while a load is running', async () => {
    const s = setup();
    s.personaStore.refresh();
    s.personaStore.refresh();
    expect(s.listPersonas.calls).toHaveLength(1);
    await s.listPersonas.calls[0].resolve([]);
    s.personaStore.refresh();
    expect(s.listPersonas.calls).toHaveLength(2);
  });

  it('is an error only if the first load fails', async () => {
    const s = setup();
    s.personaStore.reload();
    await s.listPersonas.calls[0].reject(new ApiError(500, 'x'));
    expect(s.personaStore.getSnapshot().status).toBe('error');
    s.personaStore.reload();
    expect(s.personaStore.getSnapshot().status).toBe('loading');
    await s.listPersonas.calls[1].resolve([persona('ethan')]);
    s.personaStore.reload();
    await s.listPersonas.calls[2].reject(new ApiError(500, 'x'));
    expect(s.personaStore.getSnapshot()).toMatchObject({ status: 'ready', loadNo: 2 });
    expect(names(s)).toEqual(['ethan']);
  });

  it('requests nothing without the permission', () => {
    const s = setup({ canRead: false });
    s.personaStore.refresh();
    expect(s.listPersonas.calls).toHaveLength(0);
    expect(s.personaStore.getSnapshot().status).toBe('forbidden');
  });

  it('is forbidden after a 403', async () => {
    const s = setup();
    s.personaStore.reload();
    await s.listPersonas.calls[0].reject(new ApiError(403, 'x'));
    expect(s.personaStore.getSnapshot().status).toBe('forbidden');
  });

  it('sorts a changed persona by its time', async () => {
    const s = setup();
    s.personaStore.reload();
    await s.listPersonas.calls[0].resolve([
      persona('new', { updatedAtUtc: '2026-03-01T00:00:00Z' }),
      persona('old', { updatedAtUtc: '2026-01-01T00:00:00Z' }),
    ]);
    s.personaStore.put(persona('between', { updatedAtUtc: '2026-02-01T00:00:00Z' }));
    expect(names(s)).toEqual(['new', 'between', 'old']);
    s.personaStore.put(persona('old', { updatedAtUtc: '2026-04-01T00:00:00.1234567Z' }));
    expect(names(s)).toEqual(['old', 'new', 'between']);
  });

  it('remembers deleted memories through later loads', async () => {
    const s = setup();
    s.personaStore.reload();
    s.personaStore.removeFact('fact');
    await s.listPersonas.calls[0].resolve([persona('ethan')]);
    expect(names(s)).toEqual(['ethan']);
    expect([...s.personaStore.getSnapshot().deletedFactIds]).toEqual(['fact']);
  });

  it.each(['put', 'remove'] as const)('discards a load that a %s has overtaken and loads again', async (change) => {
    const s = setup({ personas: [] });
    const loadNo = s.personaStore.reload();
    await s.listPersonas.calls[0].resolve([persona('ethan')]);
    const later = s.personaStore.reload();
    if (change === 'put') s.personaStore.put(persona('lily'));
    else s.personaStore.remove('ethan');
    await s.listPersonas.calls[1].resolve([persona('ethan')]);

    expect(names(s)).toEqual(change === 'put' ? ['lily', 'ethan'] : []);
    expect(s.personaStore.getSnapshot().loadNo).toBe(loadNo);
    expect(s.listPersonas.calls).toHaveLength(3);
    await s.listPersonas.calls[2].resolve([persona('arthur')]);
    expect(names(s)).toEqual(['arthur']);
    expect(s.personaStore.getSnapshot().loadNo).toBe(later);
  });
});
