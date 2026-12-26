import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import { persona, setup } from '../chat/testing';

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
});
