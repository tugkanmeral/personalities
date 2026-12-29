import { ApiError, apiJson, apiVoid, isAbortError } from '@shared/client';
import type { TenantUser } from '@shared/types';
import { hasCode, NOT_SENT } from './errors';

export type TeamUser = Pick<TenantUser, 'id' | 'email' | 'displayName' | 'role' | 'isActive' | 'lastLoginAtUtc'>;
type Editable = Pick<TeamUser, 'displayName' | 'role' | 'isActive'>;
/** Only what the manager really changed. */
export type UserChange = Partial<Editable>;

export interface NewUser extends Pick<TeamUser, 'email' | 'displayName' | 'role'> {
  password: string;
}

export const ROLE_OPTIONS: { value: TeamUser['role']; label: string }[] = [
  { value: 'user', label: 'User' },
  { value: 'manager', label: 'Manager' },
];

interface SaveApi {
  list(): Promise<TeamUser[]>;
  put(id: string, body: Editable): Promise<TeamUser>;
}

export const USERS = '/api/users';
const pathOf = (id: string) => `${USERS}/${encodeURIComponent(id)}`;

const saveApi: SaveApi = {
  list: () => apiJson(USERS),
  put: (id, body) => apiJson(pathOf(id), { method: 'PUT', body }),
};

/** The edited fields that differ from the person. */
export function changedFields(user: TeamUser, edits: UserChange): UserChange {
  return Object.fromEntries(Object.entries(edits).filter(([field, value]) => value !== user[field as keyof Editable]));
}

export function mergeUserChange({ displayName, role, isActive }: Editable, change: UserChange): Editable {
  return { displayName, role, isActive, ...change };
}

/**
 * The server replaces name, role and access together, so they are read again first. Otherwise a rename could
 * reactivate somebody whom another manager has just deactivated.
 */
export async function saveUser(id: string, change: UserChange, api = saveApi): Promise<TeamUser> {
  let users: TeamUser[];
  try {
    users = await api.list();
  } catch (err) {
    if (isAbortError(err) || hasCode(err, 'forbidden')) throw err;
    throw new ApiError(0, NOT_SENT, 'not_sent');
  }
  const current = users.find((user) => user.id === id);
  if (!current) throw new ApiError(404, 'User not found.', 'user_not_found');
  return api.put(id, mergeUserChange(current, change));
}

export function createUser(body: NewUser): Promise<TeamUser> {
  return apiJson(USERS, { method: 'POST', body });
}

export function deactivateUser(id: string): Promise<void> {
  return apiVoid(pathOf(id), { method: 'DELETE' });
}

export function resetPassword(id: string, newPassword: string): Promise<TeamUser> {
  return apiJson(`${pathOf(id)}/reset-password`, { method: 'POST', body: { newPassword } });
}
