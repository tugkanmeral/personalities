import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import {
  addUserErrors,
  changePasswordErrors,
  editUserErrors,
  mayHaveHappened,
  packageErrorText,
  resetPasswordErrors,
  teamErrorText,
} from './errors';

const refused = (status: number, code: string, text = 'Server text.') => new ApiError(status, text, code);
const NETWORK_ERROR = new TypeError('Failed to fetch');
const DATABASE_DOWN = refused(503, 'database_unavailable');
const BAD_GATEWAY = Object.assign(new ApiError(502, 'Request failed (HTTP 502).'), { isGeneric: true });
const SERVER_TEXT = { form: 'Server text.' };

describe('mayHaveHappened', () => {
  it.each([
    ['a lost connection', NETWORK_ERROR, true],
    ['a timeout', new DOMException('Too late', 'TimeoutError'), true],
    ['502 without text', BAD_GATEWAY, true],
    ['503 with text', DATABASE_DOWN, true],
    ['a session that could not be renewed', refused(503, 'refresh_unavailable'), false],
    ['a change that was never sent', refused(0, 'not_sent'), false],
    ['a refusal', refused(409, 'last_manager'), false],
    ['the end of the session', new DOMException('Over', 'AbortError'), false],
  ])('%s', (_name, err, expected) => {
    expect(mayHaveHappened(err)).toBe(expected);
  });
});

it('describes a package that could not be changed', () => {
  expect(packageErrorText(DATABASE_DOWN, 'Starter Pack')).toBe(
    'The server did not confirm the change. Check whether Starter Pack is on or off.'
  );
  expect(packageErrorText(refused(403, 'forbidden'), 'Starter Pack')).toBe('Could not change Starter Pack. Server text.');
});

describe('team', () => {
  it.each([
    [NETWORK_ERROR, 'The server did not confirm the change. Check the list'],
    [refused(403, 'insufficient_rights'), 'This account has more rights than your own'],
    [refused(403, 'forbidden'), 'Server text.'],
    [refused(409, 'tenant_busy'), 'Someone else is changing the team right now.'],
    [refused(409, 'user_limit_reached'), 'Your workspace has reached its limit of active users.'],
    [refused(409, 'last_manager'), 'Your workspace needs at least one active manager.'],
    [refused(409, 'self_change'), 'Server text.'],
    [refused(400, 'invalid_role'), 'Server text.'],
    [refused(0, 'not_sent', 'Nothing was changed.'), 'Nothing was changed.'],
  ])('%s', (err, text) => {
    expect(teamErrorText(err)).toContain(text);
    expect(editUserErrors(err, false).form).toContain(text);
  });

  it.each([
    ['answer lost', NETWORK_ERROR, 'form', 'Anna may have been added.'],
    ['rights', refused(403, 'insufficient_rights'), 'form', 'You cannot give someone more rights'],
    ['email in use', refused(409, 'email_in_use'), 'email', 'This email address is already in use.'],
    ['workspace gone', refused(404, 'tenant_not_found'), 'form', 'Your workspace is no longer available.'],
    ['limit', refused(409, 'user_limit_reached'), 'form', 'reached its limit of active users'],
    ['password', refused(400, 'invalid_password'), 'password', 'Server text.'],
    ['email', refused(400, 'validation_error', 'Email is too long.'), 'email', 'Email is too long.'],
    ['name', refused(400, 'validation_error', 'Display name is too long.'), 'displayName', 'Display name is too long.'],
    ['another field', refused(400, 'validation_error', 'Active is missing.'), 'form', 'Active is missing.'],
  ])('add: %s', (_name, err, field, text) => {
    expect(addUserErrors(err, 'Anna')).toEqual({ [field]: expect.stringContaining(text) });
  });

  it('edit: tells rights given from rights the person already has', () => {
    const err = refused(403, 'insufficient_rights');
    expect(editUserErrors(err, true).form).toContain('You cannot give someone more rights');
    expect(editUserErrors(err, false).form).toContain('This account has more rights than your own');
  });

  it('edit: shows a refused name at its field', () => {
    const err = refused(400, 'validation_error', 'Display name is too long.');
    expect(editUserErrors(err, false)).toEqual({ displayName: 'Display name is too long.' });
  });

  it.each([
    ['unconfirmed', DATABASE_DOWN, { form: expect.stringContaining('Set it again to be sure.') }],
    ['password', refused(400, 'invalid_password'), { password: 'Server text.' }],
    ['conflict', refused(409, 'conflict'), { form: 'This account was changed at the same time. Please try again.' }],
    ['rights', refused(403, 'insufficient_rights'), { form: expect.stringContaining('more rights than your own') }],
    ['own account', refused(409, 'self_change'), SERVER_TEXT],
  ])('reset: %s', (_name, err, errors) => {
    expect(resetPasswordErrors(err)).toEqual(errors);
  });
});

describe('own password', () => {
  it.each([
    ['unconfirmed', DATABASE_DOWN, { form: expect.stringContaining('may or may not have been changed') }],
    ['lost', NETWORK_ERROR, { form: expect.stringContaining('may or may not have been changed') }],
    ['wrong', refused(400, 'invalid_current_password'), { current: 'The current password is incorrect.' }],
    ['refused', refused(400, 'invalid_password'), { next: 'Server text.' }],
    ['conflict', refused(409, 'conflict'), { form: expect.stringContaining('Your password was not changed.') }],
    ['limit', refused(429, 'rate_limited'), { form: 'Too many attempts. Wait a minute and try again.' }],
    ['session', refused(503, 'refresh_unavailable'), { form: expect.stringContaining('Could not renew your session.') }],
    ['other', refused(400, 'other'), SERVER_TEXT],
  ])('%s', (_name, err, errors) => {
    expect(changePasswordErrors(err)).toEqual(errors);
  });
});
