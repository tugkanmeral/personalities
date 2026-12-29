import React, { useState } from 'react';
import { RotateCw } from 'lucide-react';
import { ApiError } from '@shared/client';
import { ErrorBanner, Field, LogoTile } from '../components/ui';
import { useAuth } from './AuthContext';

function loginErrorText(err: unknown): string {
  if (!(err instanceof ApiError) || err.status >= 500) {
    return 'The service is unavailable right now. Please try again.';
  }
  // One text for every rejected sign-in: never hint at suspended or inactive accounts.
  if (err.status === 401) return 'Incorrect email or password.';
  if (err.status === 429) return 'Too many attempts. Wait a minute and try again.';
  return err.message;
}

export function LoginPage() {
  const { login, notice } = useAuth();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (submitting) return;
    setSubmitting(true);
    setError(null);
    try {
      await login(email.trim(), password);
      // A tenant account is refused without an error, and this page stays.
      setPassword('');
    } catch (err) {
      setError(loginErrorText(err));
      if (err instanceof ApiError && err.status === 401) setPassword('');
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <div className="min-h-screen bg-slate-950 text-slate-100 flex items-center justify-center p-4">
      <div className="w-full max-w-sm bg-slate-900/70 border border-slate-800 rounded-2xl p-5 shadow-xl space-y-5">
        <div className="flex items-center gap-3">
          <LogoTile />
          <h1 className="text-lg font-bold tracking-tight">Sign in to PersonaLab</h1>
        </div>

        {error ? (
          <ErrorBanner>{error}</ErrorBanner>
        ) : (
          notice && (
            <div
              role="status"
              className={`text-xs leading-relaxed px-4 py-3 rounded-xl border ${
                notice.kind === 'error'
                  ? 'border-amber-500/30 bg-amber-500/10 text-amber-300'
                  : 'border-slate-700 bg-slate-800/60 text-slate-300'
              }`}
            >
              {notice.text}
              {notice.link && (
                <a href={notice.link.href} className="block mt-1.5 font-semibold underline">
                  {notice.link.label}
                </a>
              )}
            </div>
          )
        )}

        <form onSubmit={handleSubmit} className="space-y-4">
          <Field
            label="Email"
            type="email"
            name="email"
            autoComplete="username"
            autoFocus
            required
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
          <Field
            label="Password"
            type="password"
            name="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
          <button
            type="submit"
            disabled={submitting}
            className="w-full px-5 py-2.5 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-sm font-semibold text-white shadow-lg shadow-indigo-600/20 transition"
          >
            {submitting ? 'Signing in…' : 'Sign in'}
          </button>
        </form>

        <p className="text-[11px] text-slate-500 text-center">Platform admins only.</p>
      </div>
    </div>
  );
}

/** Covers the app until it is known whether a session exists, so the login form never flashes. */
export function AuthSplash() {
  const { status, retry } = useAuth();
  return (
    <div className="min-h-screen bg-slate-950 text-slate-100 flex flex-col items-center justify-center gap-4 p-4">
      <LogoTile />
      {status === 'unavailable' ? (
        <>
          <p role="alert" className="text-sm text-slate-300">
            Cannot reach the PersonaLab server.
          </p>
          <button
            type="button"
            onClick={retry}
            className="flex items-center gap-1.5 text-xs px-3 py-1.5 rounded-lg bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 transition"
          >
            <RotateCw className="w-3.5 h-3.5" />
            Retry
          </button>
        </>
      ) : (
        <p role="status" className="flex items-center gap-2 text-sm text-slate-400">
          <RotateCw className="w-4 h-4 animate-spin" />
          Restoring your session…
        </p>
      )}
    </div>
  );
}
