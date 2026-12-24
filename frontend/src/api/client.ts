import { AuthSession } from '../types';

// Single entry point for every backend call. The access token, the selected tenant and the request
// epoch live only in this module's memory: never in React state, window, localStorage or sessionStorage.

export class ApiError extends Error {
  status: number;
  code?: string;
  /** The server sent no text of its own; the message is only a stand-in. */
  isGeneric = false;

  constructor(status: number, message: string, code?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
  }
}

export interface ApiInit {
  method?: string;
  body?: unknown;
  signal?: AbortSignal;
  /** undefined = current selection; null = never send X-Tenant-Id */
  tenantId?: string | null;
}

export type RefreshOutcome =
  | { kind: 'ok'; session: AuthSession }
  | { kind: 'rejected' }
  | { kind: 'unavailable'; status: number }
  | { kind: 'superseded' };

export type SessionEvent =
  | { type: 'lost' }
  | { type: 'signed-out-elsewhere' }
  /** Another tab signed in as someone else: local state is cleared, the session must be restored again. */
  | { type: 'switched-elsewhere' }
  | { type: 'identity-changed'; session: AuthSession }
  | { type: 'refreshed'; session: AuthSession }
  | { type: 'tenant-not-found' };

const AUTH_LOCK_NAME = 'personalab-auth';
const AUTH_CHANNEL_NAME = 'personalab-auth';
const REFRESH_CONFLICT_RETRY_MS = 300;
const REFRESH_TIMEOUT_MS = 30_000;
const LOGOUT_TIMEOUT_MS = 5_000;
/** Login and password change hash passwords, so a healthy answer can be slow. */
const CREDENTIALS_TIMEOUT_MS = 15_000;

let session: AuthSession | null = null;
let tenantOverride: string | null = null;
/** Changes whenever in-flight data requests must be dropped, including on a tenant switch. */
let epoch = 0;
/** Changes only when the signed-in identity may change; a tenant switch must not discard a running refresh. */
let sessionEpoch = 0;
let sessionController = new AbortController();
let refreshInFlight: Promise<RefreshOutcome> | null = null;

// Earlier versions persisted the Gemini key, which survived sign-out on shared browsers.
try {
  localStorage.removeItem('personalab_gemini_key');
} catch {
  // storage can be blocked by the browser
}

// ================= SESSION STATE =================

function bumpEpoch() {
  epoch++;
  sessionController.abort();
  sessionController = new AbortController();
}

function replaceSession(next: AuthSession | null) {
  sessionEpoch++;
  refreshInFlight = null;
  session = next;
  tenantOverride = null;
  bumpEpoch();
}

function sessionLost() {
  replaceSession(null);
  emit({ type: 'lost' });
}

/** Selects the tenant sent as X-Tenant-Id and drops every request made for the previous selection. */
export function setTenantOverride(id: string | null): void {
  if (tenantOverride === id) return;
  tenantOverride = id;
  bumpEpoch();
}

// ================= EVENTS & CROSS-TAB SYNC =================

const listeners = new Set<(e: SessionEvent) => void>();
let channel: BroadcastChannel | null = null;

function emit(event: SessionEvent) {
  for (const listener of [...listeners]) listener(event);
}

export function onSessionEvent(fn: (e: SessionEvent) => void): () => void {
  listeners.add(fn);
  if (!channel && typeof BroadcastChannel !== 'undefined') {
    channel = new BroadcastChannel(AUTH_CHANNEL_NAME);
    channel.onmessage = (e: MessageEvent) => handleOtherTab(e.data?.userId ?? null);
  }
  return () => {
    listeners.delete(fn);
    if (listeners.size === 0) {
      channel?.close();
      channel = null;
    }
  };
}

// Only the user id is shared between tabs, never a token.
function announceIdentity(userId: string | null) {
  channel?.postMessage({ userId });
}

function handleOtherTab(userId: string | null) {
  if (userId === null) {
    // A refresh that is still running would otherwise sign this tab in after the other one signed out.
    if (!session && !refreshInFlight) return;
    replaceSession(null);
    emit({ type: 'signed-out-elsewhere' });
  } else if (userId !== session?.user.id) {
    replaceSession(null);
    emit({ type: 'switched-elsewhere' });
  }
}

// ================= AUTH CALLS =================

let lockChain: Promise<unknown> = Promise.resolve();

/**
 * The rotating refresh cookie is shared by all tabs, so every call that replaces it runs one at a time.
 * Every call inside the lock needs a timeout: a hung one would block sign-in and refresh in all tabs.
 * navigator.locks is missing on plain-http origins other than localhost; the fallback covers this tab only.
 */
function withAuthLock<T>(fn: () => Promise<T>): Promise<T> {
  if (typeof navigator !== 'undefined' && navigator.locks) {
    return navigator.locks.request(AUTH_LOCK_NAME, fn) as Promise<T>;
  }
  const run = lockChain.then(fn, fn);
  lockChain = run.catch(() => undefined);
  return run;
}

/** /api/auth/* only: no X-Tenant-Id and no refresh on 401. */
function rawAuthFetch(
  path: string,
  init: { body?: unknown; token?: string; signal?: AbortSignal; keepalive?: boolean } = {}
): Promise<Response> {
  const headers: Record<string, string> = {};
  if (init.token) headers.Authorization = `Bearer ${init.token}`;
  if (init.body !== undefined) headers['Content-Type'] = 'application/json';
  return fetch(path, {
    method: 'POST',
    headers,
    body: init.body === undefined ? undefined : JSON.stringify(init.body),
    credentials: 'same-origin',
    signal: init.signal,
    keepalive: init.keepalive,
  });
}

async function requestRefresh(): Promise<
  { kind: 'ok'; session: AuthSession } | { kind: 'rejected' } | { kind: 'unavailable'; status: number }
> {
  try {
    const signal = AbortSignal.timeout(REFRESH_TIMEOUT_MS);
    for (let attempt = 0; ; attempt++) {
      const res = await rawAuthFetch('/api/auth/refresh', { signal });
      if (res.ok) return { kind: 'ok', session: await res.json() };
      if (res.status === 401 || res.status === 403) return { kind: 'rejected' };
      // The cookie was rotated a moment ago; the browser may already hold its replacement.
      if (res.status === 409 && attempt === 0 && (await readApiError(res)).code === 'refresh_conflict') {
        await new Promise((resolve) => setTimeout(resolve, REFRESH_CONFLICT_RETRY_MS));
        continue;
      }
      return { kind: 'unavailable', status: res.status };
    }
  } catch {
    return { kind: 'unavailable', status: 0 };
  }
}

/** Single-flight: concurrent callers share one request. */
export function refreshSession(): Promise<RefreshOutcome> {
  if (refreshInFlight) return refreshInFlight;

  const startSessionEpoch = sessionEpoch;
  const startToken = session?.accessToken;

  const run = withAuthLock<RefreshOutcome>(async () => {
    if (sessionEpoch !== startSessionEpoch) return { kind: 'superseded' };
    // Replaced while waiting for the lock (for example by a password change).
    if (session && session.accessToken !== startToken) return { kind: 'ok', session };

    const outcome = await requestRefresh();
    if (sessionEpoch !== startSessionEpoch) return { kind: 'superseded' };
    if (outcome.kind !== 'ok') return outcome;

    if (session && session.user.id !== outcome.session.user.id) {
      replaceSession(outcome.session);
      emit({ type: 'identity-changed', session: outcome.session });
      return { kind: 'superseded' };
    }
    session = outcome.session;
    emit({ type: 'refreshed', session });
    return outcome;
  }).finally(() => {
    if (refreshInFlight === run) refreshInFlight = null;
  });

  refreshInFlight = run;
  return run;
}

export function login(email: string, password: string): Promise<AuthSession> {
  return withAuthLock(async () => {
    const res = await rawAuthFetch('/api/auth/login', {
      body: { email, password },
      signal: AbortSignal.timeout(CREDENTIALS_TIMEOUT_MS),
    });
    if (!res.ok) throw await readApiError(res);
    const next: AuthSession = await res.json();
    replaceSession(next);
    announceIdentity(next.user.id);
    return next;
  });
}

export async function changePassword(currentPassword: string, newPassword: string): Promise<AuthSession> {
  const startSessionEpoch = sessionEpoch;

  const attempt = () =>
    withAuthLock(async () => {
      if (sessionEpoch !== startSessionEpoch) throw supersededError();
      const res = await rawAuthFetch('/api/auth/change-password', {
        body: { currentPassword, newPassword },
        token: session?.accessToken,
        signal: AbortSignal.timeout(CREDENTIALS_TIMEOUT_MS),
      });
      if (!res.ok) return { error: await readApiError(res) };
      const next: AuthSession = await res.json();
      if (sessionEpoch !== startSessionEpoch) throw supersededError();
      session = next;
      return { session: next };
    });

  let result = await attempt();
  if (isExpiredToken(result.error)) {
    // Outside the lock: refreshSession takes it itself.
    await renewOrThrow(startSessionEpoch, () => sessionEpoch);
    result = await attempt();
    if (isExpiredToken(result.error)) sessionLost();
  }
  if (result.error) throw result.error;
  return result.session!;
}

function isExpiredToken(error: ApiError | undefined): boolean {
  return error?.status === 401 && error.code !== 'invalid_current_password';
}

/** Signs out locally at once; the result says whether the server revoked the refresh cookie. */
export async function logout(): Promise<{ serverConfirmed: boolean }> {
  replaceSession(null);
  announceIdentity(null);
  try {
    const res = await withAuthLock(() =>
      rawAuthFetch('/api/auth/logout', { signal: AbortSignal.timeout(LOGOUT_TIMEOUT_MS), keepalive: true })
    );
    return { serverConfirmed: res.ok };
  } catch {
    return { serverConfirmed: false };
  }
}

// ================= DATA CALLS =================

/** Resolves on any HTTP status, like fetch. Renews an expired session once and repeats the request once. */
export async function apiFetch(path: string, init: ApiInit = {}): Promise<Response> {
  const startEpoch = epoch;
  const tenantId = path.startsWith('/api/auth/') ? null : init.tenantId === undefined ? tenantOverride : init.tenantId;
  const signal = init.signal
    ? AbortSignal.any([init.signal, sessionController.signal])
    : sessionController.signal;
  const body = init.body === undefined ? undefined : JSON.stringify(init.body);

  const send = async (token: string | undefined): Promise<Response> => {
    const headers: Record<string, string> = {};
    if (token) headers.Authorization = `Bearer ${token}`;
    if (body !== undefined) headers['Content-Type'] = 'application/json';
    if (tenantId) headers['X-Tenant-Id'] = tenantId;
    const res = await fetch(path, { method: init.method, headers, body, credentials: 'same-origin', signal });
    // The answer belongs to a previous session or tenant.
    if (epoch !== startEpoch) throw supersededError();
    return res;
  };

  const sentToken = session?.accessToken;
  let res = await send(sentToken);

  if (res.status === 401) {
    if (session?.accessToken === sentToken) {
      await renewOrThrow(startEpoch, () => epoch);
    }
    // Safe for POST too: a 401 is produced before the endpoint runs.
    const retryToken = session?.accessToken;
    res = await send(retryToken);
    if (res.status === 401 && session?.accessToken === retryToken) sessionLost();
    return res;
  }

  if (res.status === 404 && tenantId) {
    const { code } = await readApiError(res.clone());
    if (epoch !== startEpoch) throw supersededError();
    if (code === 'tenant_not_found' && tenantId === tenantOverride) emit({ type: 'tenant-not-found' });
  }
  return res;
}

async function renewOrThrow(startEpoch: number, currentEpoch: () => number): Promise<void> {
  const outcome = await refreshSession();
  if (currentEpoch() !== startEpoch || outcome.kind === 'superseded') throw supersededError();
  if (outcome.kind === 'rejected') {
    sessionLost();
    throw new ApiError(401, 'Your session has expired. Please sign in again.', 'session_expired');
  }
  if (outcome.kind === 'unavailable') {
    throw new ApiError(outcome.status, 'Could not renew your session. Please try again.', 'refresh_unavailable');
  }
}

/** Throws ApiError when the response is not successful. */
export async function apiJson<T>(path: string, init?: ApiInit): Promise<T> {
  const res = await apiFetch(path, init);
  if (!res.ok) throw await readApiError(res);
  return res.json();
}

/** Like apiJson, for responses without a body. */
export async function apiVoid(path: string, init?: ApiInit): Promise<void> {
  const res = await apiFetch(path, init);
  if (!res.ok) throw await readApiError(res);
}

// ================= ERRORS =================

/** Parses {error, code}; tolerates an empty or non-JSON body. */
export async function readApiError(res: Response): Promise<ApiError> {
  let message: string | undefined;
  let code: string | undefined;
  try {
    const data = await res.json();
    if (typeof data?.error === 'string' && data.error) message = data.error;
    if (typeof data?.code === 'string') code = data.code;
  } catch (err) {
    if (isAbortError(err)) throw err;
  }
  const error = new ApiError(res.status, message ?? `Request failed (HTTP ${res.status}).`, code);
  error.isGeneric = message === undefined;
  return error;
}

/** Text for the user from anything a request can throw. */
export function errorText(err: unknown): string {
  return err instanceof ApiError ? err.message : 'Could not reach the server. Please try again.';
}

/**
 * For a request that changes data: no answer of the server itself arrived (lost connection, proxy timeout),
 * so the change may have been made all the same.
 */
export function isOutcomeUnknown(err: unknown): boolean {
  if (err instanceof ApiError) return err.status >= 500 && err.isGeneric;
  return !isAbortError(err);
}

export function isAbortError(e: unknown): boolean {
  return e instanceof DOMException && e.name === 'AbortError';
}

function supersededError() {
  return new DOMException('The request belongs to a previous session.', 'AbortError');
}
