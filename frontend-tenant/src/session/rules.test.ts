import { describe, expect, it } from 'vitest';
import { ApiError } from '@shared/client';
import type { AuthUser } from '@shared/types';
import { isPlatformAccount, signInErrorText } from './rules';

const user: AuthUser = {
  id: 'u1',
  email: 'ada@example.com',
  displayName: 'Ada',
  role: 'user',
  tenantId: 't1',
  tenantName: 'Acme',
  permissions: [],
};

describe('isPlatformAccount', () => {
  it('is true only without a workspace', () => {
    expect(isPlatformAccount({ ...user, tenantId: null, tenantName: null })).toBe(true);
    expect(isPlatformAccount(user)).toBe(false);
  });
});

describe('signInErrorText', () => {
  const unavailable = 'The service is unavailable right now. Please try again.';

  it.each([
    ['a network error', new TypeError('Failed to fetch'), unavailable],
    ['status 500', new ApiError(500, 'Internal detail'), unavailable],
    ['status 503', new ApiError(503, 'Internal detail'), unavailable],
    ['status 401', new ApiError(401, 'The account is suspended.'), 'Incorrect email or password.'],
    ['status 429', new ApiError(429, 'Slow down'), 'Too many attempts. Wait a minute and try again.'],
    ['any other status', new ApiError(400, 'Email is required.'), 'Email is required.'],
  ])('%s', (_name, error, text) => {
    expect(signInErrorText(error)).toBe(text);
  });
});
