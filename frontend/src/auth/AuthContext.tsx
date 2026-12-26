import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import * as api from '@shared/client';
import { Permission } from '@shared/permissions';
import { AuthUser, Tenant } from '@shared/types';
import { Notice } from '../components/ui';
import { tenantAppUrl } from './tenantApp';

const TENANT_ACCOUNT_NOTICE: Notice = tenantAppUrl
  ? {
      kind: 'error',
      text: 'This sign-in is for platform admins only. Your workspace has its own app; please sign in there.',
      link: { href: tenantAppUrl, label: 'Open PersonaLab' },
    }
  : {
      kind: 'error',
      text: 'This sign-in is for platform admins only. Your workspace has its own app. Ask your PersonaLab contact for its address.',
    };

/** Tells the other tabs of this app why the session ended; api.logout() only tells them that it did. */
const refusalChannel = new BroadcastChannel('personalab-admin-refusal');

export type AuthStatus = 'loading' | 'anonymous' | 'authenticated' | 'unavailable';

export interface SelectedTenant {
  id: string;
  name: string;
}

export interface AuthContextValue {
  status: AuthStatus;
  user: AuthUser | null;
  /** Shown on the login page, or as a toast while signed in. Survives the workspace remount. */
  notice: Notice | null;
  clearNotice(): void;
  hasPermission(p: Permission): boolean;
  /** Throws ApiError. */
  login(email: string, password: string): Promise<void>;
  logout(): Promise<void>;
  /** Throws ApiError. */
  changePassword(current: string, next: string): Promise<void>;
  /** Leaves the 'unavailable' state by trying to restore the session again. */
  retry(): void;
  tenants: Tenant[];
  tenantsLoading: boolean;
  tenantsError: string | null;
  reloadTenants(): Promise<void>;
  /** null = platform context. */
  selectedTenant: SelectedTenant | null;
  selectTenant(t: SelectedTenant | null): void;
  isPlatformContext: boolean;
  /** Changes whenever the workspace must forget everything it holds. */
  workspaceKey: string;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) throw new Error('useAuth must be used inside AuthProvider.');
  return value;
}

export function AuthProvider({ children }: { children: React.ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>('loading');
  const [user, setUser] = useState<AuthUser | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);
  const [tenants, setTenants] = useState<Tenant[]>([]);
  const [tenantsLoading, setTenantsLoading] = useState(false);
  const [tenantsError, setTenantsError] = useState<string | null>(null);
  const [selectedTenant, setSelectedTenant] = useState<SelectedTenant | null>(null);
  const restoreSeqRef = useRef(0);
  const tenantsSeqRef = useRef(0);

  const permissions = useMemo(() => new Set(user?.permissions ?? []), [user]);
  const hasPermission = useCallback((p: Permission) => permissions.has(p), [permissions]);

  const applyIdentity = useCallback((nextUser: AuthUser | null, nextStatus: AuthStatus, nextNotice: Notice | null) => {
    tenantsSeqRef.current++;
    setUser(nextUser);
    setStatus(nextStatus);
    setNotice(nextNotice);
    setTenants([]);
    setTenantsLoading(false);
    setTenantsError(null);
    setSelectedTenant(null);
  }, []);

  /** Every way into the workspace goes through here; tenant accounts belong to the tenant app. */
  const admit = useCallback(
    (nextUser: AuthUser) => {
      if (nextUser.tenantId === null) {
        applyIdentity(nextUser, 'authenticated', null);
      } else {
        applyIdentity(null, 'anonymous', TENANT_ACCOUNT_NOTICE);
        // Otherwise every reload would find the same cookie again.
        api.logout();
        // After logout(), whose own message makes the other tabs show that somebody signed out.
        refusalChannel.postMessage(null);
      }
    },
    [applyIdentity]
  );

  const restoreSession = useCallback(async () => {
    const seq = ++restoreSeqRef.current;
    setStatus('loading');
    const outcome = await api.refreshSession();
    if (seq !== restoreSeqRef.current) return;
    if (outcome.kind === 'ok') admit(outcome.session.user);
    // Normal on a first visit, so there is no error text.
    else if (outcome.kind === 'rejected') applyIdentity(null, 'anonymous', null);
    else if (outcome.kind === 'unavailable') setStatus('unavailable');
    // 'superseded': the event that replaced the session has already set the state.
  }, [admit, applyIdentity]);

  const reloadTenants = useCallback(async () => {
    const seq = ++tenantsSeqRef.current;
    setTenantsLoading(true);
    setTenantsError(null);
    while (seq === tenantsSeqRef.current) {
      try {
        // tenantId null: a stale selection would make the list itself answer 404.
        const list = await api.apiJson<Tenant[]>('/api/tenants', { tenantId: null });
        if (seq === tenantsSeqRef.current) setTenants(list);
      } catch (err) {
        // A tenant switch drops every request; this list does not depend on the selection, so ask again.
        // A changed session has already moved the sequence on, which ends the loop.
        if (api.isAbortError(err)) continue;
        if (seq === tenantsSeqRef.current) {
          setTenantsError(err instanceof api.ApiError ? err.message : 'Could not load tenants.');
        }
      }
      break;
    }
    if (seq === tenantsSeqRef.current) setTenantsLoading(false);
  }, []);

  const selectTenant = useCallback((t: SelectedTenant | null) => {
    // Before the state change, so the remounted workspace already sends the new header.
    api.setTenantOverride(t?.id ?? null);
    setSelectedTenant(t);
  }, []);

  useEffect(
    () =>
      api.onSessionEvent((event) => {
        switch (event.type) {
          case 'lost':
            applyIdentity(null, 'anonymous', {
              kind: 'error',
              text: 'Your session has expired. Please sign in again.',
            });
            break;
          case 'signed-out-elsewhere':
            applyIdentity(null, 'anonymous', { kind: 'success', text: 'You signed out in another tab.' });
            break;
          case 'switched-elsewhere':
            applyIdentity(null, 'loading', null);
            restoreSession();
            break;
          case 'identity-changed':
            admit(event.session.user);
            break;
          case 'refreshed':
            setUser(event.session.user);
            break;
          case 'tenant-not-found':
            selectTenant(null);
            setNotice({ kind: 'error', text: 'The selected tenant no longer exists.' });
            reloadTenants();
            break;
        }
      }),
    [admit, applyIdentity, restoreSession, selectTenant, reloadTenants]
  );

  useEffect(() => {
    refusalChannel.onmessage = () => setNotice(TENANT_ACCOUNT_NOTICE);
    return () => {
      refusalChannel.onmessage = null;
    };
  }, []);

  useEffect(() => {
    restoreSession();
    return () => {
      restoreSeqRef.current++;
    };
  }, [restoreSession]);

  const userId = user?.id;
  const canManageTenants = status === 'authenticated' && hasPermission('tenants:manage');
  useEffect(() => {
    if (userId && canManageTenants) reloadTenants();
  }, [userId, canManageTenants, reloadTenants]);

  const login = useCallback(
    async (email: string, password: string) => {
      const session = await api.login(email, password);
      admit(session.user);
    },
    [admit]
  );

  const logout = useCallback(async () => {
    const pending = api.logout();
    applyIdentity(null, 'anonymous', null);
    const { serverConfirmed } = await pending;
    if (!serverConfirmed) {
      setNotice({
        kind: 'error',
        text: 'You are signed out in this tab, but the server could not confirm it. Reloading may sign you back in. On a shared computer, sign in and out again once the server is reachable.',
      });
    }
  }, [applyIdentity]);

  const changePassword = useCallback(async (current: string, next: string) => {
    const session = await api.changePassword(current, next);
    setUser(session.user);
    setNotice({ kind: 'success', text: 'Password changed. Other devices were signed out.' });
  }, []);

  const clearNotice = useCallback(() => setNotice(null), []);

  // A rename shows up as soon as the list is reloaded; the id, and so the workspace, stays the same.
  const selectedId = selectedTenant?.id;
  const selectedName = tenants.find((t) => t.id === selectedId)?.name ?? selectedTenant?.name;
  const currentTenant = useMemo<SelectedTenant | null>(
    () => (selectedId !== undefined && selectedName !== undefined ? { id: selectedId, name: selectedName } : null),
    [selectedId, selectedName]
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      user,
      notice,
      clearNotice,
      hasPermission,
      login,
      logout,
      changePassword,
      retry: restoreSession,
      tenants,
      tenantsLoading,
      tenantsError,
      reloadTenants,
      selectedTenant: currentTenant,
      selectTenant,
      isPlatformContext: hasPermission('tenants:impersonate') && currentTenant === null,
      workspaceKey: `${user?.id ?? ''}:${currentTenant?.id ?? 'platform'}`,
    }),
    [
      status,
      user,
      notice,
      clearNotice,
      hasPermission,
      login,
      logout,
      changePassword,
      restoreSession,
      tenants,
      tenantsLoading,
      tenantsError,
      reloadTenants,
      currentTenant,
      selectTenant,
    ]
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
