import { describe, expect, it, vi } from 'vitest';
import { ApiError } from '@shared/client';
import { changedFields, mergeUserChange, saveUser, type TeamUser } from './team';

const anna: TeamUser = {
  id: 'anna',
  email: 'anna@example.test',
  displayName: 'Anna',
  role: 'user',
  isActive: true,
  lastLoginAtUtc: null,
};

describe('changedFields', () => {
  it.each([
    ['nothing edited', {}, {}],
    ['edited and set back', { displayName: 'Anna', role: 'user' as const }, {}],
    ['one of two changed', { displayName: 'Anna', role: 'manager' as const }, { role: 'manager' }],
  ])('%s', (_name, edits, expected) => {
    expect(changedFields(anna, edits)).toEqual(expected);
  });

  it('compares with the person as they are now, not as they were', () => {
    expect(changedFields({ ...anna, role: 'manager' }, { role: 'user' })).toEqual({ role: 'user' });
  });
});

describe('mergeUserChange', () => {
  // Meanwhile somebody else has renamed, promoted and deactivated her.
  const current: TeamUser = { ...anna, displayName: 'Anna B.', role: 'manager', isActive: false };

  it.each([
    [{ displayName: 'Anna C.' }, { displayName: 'Anna C.', role: 'manager', isActive: false }],
    [{ role: 'user' as const }, { displayName: 'Anna B.', role: 'user', isActive: false }],
    [{ isActive: true }, { displayName: 'Anna B.', role: 'manager', isActive: true }],
  ])('changes only %o', (change, expected) => {
    expect(mergeUserChange(current, change)).toEqual(expected);
  });
});

describe('saveUser', () => {
  const api = (list: () => Promise<TeamUser[]>) => ({ list, put: vi.fn(async () => anna) });

  it('sends the change on top of the current data', async () => {
    const fake = api(async () => [{ ...anna, isActive: false }]);
    expect(await saveUser('anna', { displayName: 'Anna B.' }, fake)).toBe(anna);
    expect(fake.put).toHaveBeenCalledExactlyOnceWith('anna', { displayName: 'Anna B.', role: 'user', isActive: false });
  });

  it('treats a missing person like the server does', async () => {
    const fake = api(async () => []);
    await expect(saveUser('anna', {}, fake)).rejects.toMatchObject({ status: 404, code: 'user_not_found' });
    expect(fake.put).not.toHaveBeenCalled();
  });

  it.each([
    ['a lost connection', new TypeError('Failed to fetch'), { code: 'not_sent' }],
    ['a server error', new ApiError(503, 'x', 'database_unavailable'), { code: 'not_sent' }],
    ['a withdrawn permission', new ApiError(403, 'x', 'forbidden'), { code: 'forbidden' }],
    ['the end of the session', new DOMException('Over', 'AbortError'), { name: 'AbortError' }],
  ])('changes nothing after %s', async (_name, error, expected) => {
    const fake = api(() => Promise.reject(error));
    await expect(saveUser('anna', {}, fake)).rejects.toMatchObject(expected);
    expect(fake.put).not.toHaveBeenCalled();
  });
});
