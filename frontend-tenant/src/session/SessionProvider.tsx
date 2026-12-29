import { createContext, type ReactNode, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import * as api from '@shared/client';
import type { Permission } from '@shared/permissions';
import type { AuthUser } from '@shared/types';
import { isPlatformAccount } from './rules';

interface SessionState {
  status: 'loading' | 'anonymous' | 'authenticated' | 'unavailable';
  user: AuthUser | null;
  /** Shown on the sign-in page. */
  notice: { tone: 'info' | 'warning'; text: string } | null;
}

interface Session extends SessionState {
  clearNotice(): void;
  hasPermission(p: Permission): boolean;
  /** Throws what api.login throws. */
  signIn(email: string, password: string): Promise<void>;
  signOut(): Promise<void>;
  /** Throws what api.changePassword throws. */
  changePassword(current: string, next: string): Promise<void>;
  /** Tries to restore the session again. */
  retry(): void;
}

const RESTORING: SessionState = { status: 'loading', user: null, notice: null };
const SIGNED_OUT: SessionState = { status: 'anonymous', user: null, notice: null };

const PLATFORM_NOTICE =
  'This is a platform admin account. It has no workspace, so it cannot be used here. Sign in with a workspace account, or use the admin app.';
const UNCONFIRMED_NOTICE =
  'You are signed out in this tab, but the server could not confirm it. Reloading may sign you back in. On a shared computer, sign in and out again once the server is reachable.';

const SessionContext = createContext<Session | null>(null);

export function useSession(): Session {
  const value = useContext(SessionContext);
  if (!value) throw new Error('useSession must be used inside SessionProvider.');
  return value;
}

export function SessionProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState<SessionState>(RESTORING);
  const restoreSeqRef = useRef(0);

  /** The only way to become authenticated: it keeps platform accounts out. */
  const admit = useCallback((user: AuthUser) => {
    if (isPlatformAccount(user)) {
      setState({ ...SIGNED_OUT, notice: { tone: 'warning', text: PLATFORM_NOTICE } });
      // Otherwise every reload would find the same cookie again.
      api.logout();
    } else {
      setState({ status: 'authenticated', user, notice: null });
    }
  }, []);

  const restore = useCallback(async () => {
    const seq = ++restoreSeqRef.current;
    setState(RESTORING);
    const outcome = await api.refreshSession();
    if (seq !== restoreSeqRef.current) return;
    if (outcome.kind === 'ok') admit(outcome.session.user);
    // Normal on a first visit, so there is no error text.
    else if (outcome.kind === 'rejected') setState(SIGNED_OUT);
    else if (outcome.kind === 'unavailable') setState({ ...RESTORING, status: 'unavailable' });
    // 'superseded': whatever replaced the session has already set the state.
  }, [admit]);

  useEffect(
    () =>
      api.onSessionEvent((event) => {
        switch (event.type) {
          case 'lost':
            setState({
              ...SIGNED_OUT,
              notice: { tone: 'warning', text: 'Your session has expired. Please sign in again.' },
            });
            break;
          case 'signed-out-elsewhere':
            setState({ ...SIGNED_OUT, notice: { tone: 'info', text: 'You signed out in another tab.' } });
            break;
          case 'switched-elsewhere':
            restore();
            break;
          case 'identity-changed':
            admit(event.session.user);
            break;
          case 'refreshed':
            // During a restore this fires before the account has been judged.
            setState((prev) => (prev.user ? { ...prev, user: event.session.user } : prev));
            break;
        }
      }),
    [admit, restore]
  );

  useEffect(() => {
    restore();
    return () => {
      restoreSeqRef.current++;
    };
  }, [restore]);

  const signIn = useCallback(
    async (email: string, password: string) => {
      const session = await api.login(email, password);
      admit(session.user);
    },
    [admit]
  );

  const signOut = useCallback(async () => {
    const pending = api.logout();
    setState(SIGNED_OUT);
    const { serverConfirmed } = await pending;
    if (!serverConfirmed) {
      setState((prev) => ({ ...prev, notice: { tone: 'warning', text: UNCONFIRMED_NOTICE } }));
    }
  }, []);

  // Not through admit(): it is the same account, so the workspace stays as it is.
  const changePassword = useCallback(async (current: string, next: string) => {
    const { user } = await api.changePassword(current, next);
    setState((prev) => (prev.user ? { ...prev, user } : prev));
  }, []);

  const clearNotice = useCallback(() => setState((prev) => ({ ...prev, notice: null })), []);

  const value = useMemo<Session>(() => {
    const permissions = new Set(state.user?.permissions);
    return {
      ...state,
      clearNotice,
      hasPermission: (p) => permissions.has(p),
      signIn,
      signOut,
      changePassword,
      retry: restore,
    };
  }, [state, clearNotice, signIn, signOut, changePassword, restore]);

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}
