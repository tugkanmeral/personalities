import { ApiError } from '@shared/client';
import type { AuthUser } from '@shared/types';

/** A platform account belongs to no workspace, so this app has nothing to show it. */
export function isPlatformAccount(user: AuthUser): boolean {
  return user.tenantId === null;
}

export function signInErrorText(err: unknown): string {
  if (!(err instanceof ApiError) || err.status >= 500) {
    return 'The service is unavailable right now. Please try again.';
  }
  // One text for every rejected sign-in: never hint at suspended or inactive accounts.
  if (err.status === 401) return 'Incorrect email or password.';
  if (err.status === 429) return 'Too many attempts. Wait a minute and try again.';
  return err.message;
}
