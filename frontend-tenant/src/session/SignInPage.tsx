import { type FormEvent, useRef, useState } from 'react';
import { ApiError } from '@shared/client';
import { usePageTitle } from '../shell/usePageTitle';
import { Banner } from '../ui/Banner';
import { Button } from '../ui/Button';
import { LogoTile } from '../ui/Logo';
import { TextField } from '../ui/TextField';
import { signInErrorText } from './rules';
import { useSession } from './SessionProvider';

export function SignInPage() {
  const { signIn, notice, clearNotice } = useSession();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const passwordRef = useRef<HTMLInputElement>(null);
  usePageTitle('Sign in');

  function resetPassword() {
    setPassword('');
    passwordRef.current?.focus();
  }

  async function handleSubmit(e: FormEvent) {
    e.preventDefault();
    if (submitting) return;
    setSubmitting(true);
    setError(null);
    clearNotice();
    try {
      await signIn(email.trim(), password);
      // Only seen by a refused platform account: for everyone else this page is gone.
      resetPassword();
    } catch (err) {
      setError(signInErrorText(err));
      if (err instanceof ApiError && err.status === 401) resetPassword();
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <main className="flex min-h-dvh flex-col items-center justify-center px-4 py-10">
      <div className="w-full max-w-sm">
        <div className="mb-8 flex flex-col items-center gap-5 text-center">
          <LogoTile size="lg" />
          <h1 className="text-2xl font-semibold tracking-tight">Sign in to PersonaLab</h1>
        </div>

        <div className="space-y-5 rounded-lg border bg-surface p-6 shadow-card">
          {error ? (
            <Banner tone="danger">{error}</Banner>
          ) : (
            notice && <Banner tone={notice.tone}>{notice.text}</Banner>
          )}
          <form onSubmit={handleSubmit} className="space-y-5">
            <TextField
              label="Email"
              type="email"
              name="email"
              autoComplete="username"
              autoFocus
              required
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            <TextField
              ref={passwordRef}
              label="Password"
              type="password"
              name="password"
              autoComplete="current-password"
              required
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
            <Button type="submit" variant="primary" loading={submitting} className="w-full">
              {submitting ? 'Signing in…' : 'Sign in'}
            </Button>
          </form>
        </div>

        <p className="mt-6 text-center text-sm text-text-muted">Ask your workspace manager if you need access.</p>
      </div>
    </main>
  );
}
