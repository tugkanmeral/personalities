import { ApiError, errorText, isOutcomeUnknown } from '@shared/client';
import type { FormErrors } from '../ui/FormDialog';

export const NOT_SENT = 'Could not load the current data. Nothing was changed. Please try again.';

export const hasCode = (err: unknown, code: string) => err instanceof ApiError && err.code === code;

/**
 * Whether a refused or lost change may be stored all the same. The server answers 5xx also if only a later step
 * failed, such as signing the person out.
 */
export function mayHaveHappened(err: unknown): boolean {
  if (hasCode(err, 'refresh_unavailable') || hasCode(err, 'not_sent')) return false;
  return isOutcomeUnknown(err) || (err instanceof ApiError && err.status >= 500);
}

export function packageErrorText(err: unknown, name: string): string {
  return mayHaveHappened(err)
    ? `The server did not confirm the change. Check whether ${name} is on or off.`
    : `Could not change ${name}. ${errorText(err)}`;
}

// ================= TEAM =================

const UNCONFIRMED = 'The server did not confirm the change. Check the list before you try again.';
const TOO_MANY_RIGHTS_GIVEN = 'You cannot give someone more rights than you have yourself.';

/** What the server says about a tenant, in the words of this app. */
const TEAM_TEXTS: Record<string, string> = {
  insufficient_rights: 'This account has more rights than your own, so you cannot change it.',
  tenant_busy: 'Someone else is changing the team right now. Please try again.',
  user_limit_reached:
    'Your workspace has reached its limit of active users. Deactivate someone first, or ask the platform administrator for a higher limit.',
  tenant_not_found: 'Your workspace is no longer available.',
  last_manager: 'Your workspace needs at least one active manager.',
  conflict: 'This account was changed at the same time. Please try again.',
};

/** Also for deactivating and reactivating. */
export function teamErrorText(err: unknown): string {
  if (mayHaveHappened(err)) return UNCONFIRMED;
  const code = err instanceof ApiError ? err.code : undefined;
  return (code && TEAM_TEXTS[code]) || errorText(err);
}

export function addUserErrors(err: unknown, name: string): FormErrors<'email' | 'displayName' | 'password'> {
  if (mayHaveHappened(err)) {
    return { form: `The server did not answer. ${name} may have been added. Check the list before you try again.` };
  }
  if (hasCode(err, 'insufficient_rights')) return { form: TOO_MANY_RIGHTS_GIVEN };
  if (hasCode(err, 'email_in_use')) return { email: 'This email address is already in use.' };
  if (hasCode(err, 'invalid_password')) return { password: errorText(err) };
  if (hasCode(err, 'validation_error') && errorText(err).startsWith('Email ')) return { email: errorText(err) };
  return nameErrors(err);
}

export function editUserErrors(err: unknown, madeManager: boolean): FormErrors<'displayName'> {
  if (madeManager && hasCode(err, 'insufficient_rights')) return { form: TOO_MANY_RIGHTS_GIVEN };
  return nameErrors(err);
}

function nameErrors(err: unknown): FormErrors<'displayName'> {
  const isAboutName = hasCode(err, 'validation_error') && errorText(err).startsWith('Display name ');
  return isAboutName ? { displayName: errorText(err) } : { form: teamErrorText(err) };
}

export function resetPasswordErrors(err: unknown): FormErrors<'password'> {
  if (mayHaveHappened(err)) {
    return {
      form: 'The server did not confirm the new password. It may or may not have been changed. Set it again to be sure.',
    };
  }
  if (hasCode(err, 'invalid_password')) return { password: errorText(err) };
  return { form: teamErrorText(err) };
}

// ================= OWN PASSWORD =================

export function changePasswordErrors(err: unknown): FormErrors<'current' | 'next' | 'confirmation'> {
  if (mayHaveHappened(err)) {
    return {
      form: 'The server did not confirm the change. Your password may or may not have been changed. If you are signed out, try the new password first.',
    };
  }
  const code = err instanceof ApiError ? err.code : undefined;
  switch (code) {
    case 'invalid_current_password':
      return { current: 'The current password is incorrect.' };
    case 'invalid_password':
      return { next: errorText(err) };
    case 'conflict':
      return { form: 'Your account was changed at the same time. Your password was not changed. Please try again.' };
    case 'rate_limited':
      return { form: 'Too many attempts. Wait a minute and try again.' };
    case 'refresh_unavailable':
      return { form: 'Could not renew your session. Your password was not changed. Please try again.' };
    default:
      return { form: errorText(err) };
  }
}
