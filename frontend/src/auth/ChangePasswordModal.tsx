import React, { useState } from 'react';
import { ApiError, isAbortError } from '@shared/client';
import { MIN_PASSWORD_LENGTH } from '@shared/validation';
import { ErrorBanner, Field, Modal } from '../components/ui';
import { useAuth } from './AuthContext';

interface FormErrors {
  current?: string;
  next?: string;
  confirm?: string;
  form?: string;
}

export function ChangePasswordModal({ onClose }: { onClose: () => void }) {
  const { user, changePassword } = useAuth();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [errors, setErrors] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);

  function validate(): FormErrors {
    const found: FormErrors = {};
    if (!current) found.current = 'Enter your current password.';
    if (next.length < MIN_PASSWORD_LENGTH) found.next = `Use at least ${MIN_PASSWORD_LENGTH} characters.`;
    else if (next === current) found.next = 'Choose a password that differs from the current one.';
    if (confirm !== next) found.confirm = 'The passwords do not match.';
    return found;
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (saving) return;
    const found = validate();
    setErrors(found);
    if (Object.keys(found).length > 0) return;

    setSaving(true);
    try {
      await changePassword(current, next);
      onClose();
    } catch (err) {
      setSaving(false);
      if (isAbortError(err)) return;
      if (!(err instanceof ApiError)) {
        // No answer arrived, so the server may already have changed the password.
        setErrors({
          form: 'The service is unavailable right now, and your password may or may not have been changed. If your current password no longer works, use the new one.',
        });
      } else if (err.code === 'invalid_current_password') {
        setErrors({ current: 'The current password is incorrect.' });
      } else if (err.code === 'invalid_password') {
        setErrors({ next: err.message });
      } else if (err.status === 429) {
        setErrors({ form: 'Too many attempts. Wait a minute and try again.' });
      } else {
        setErrors({ form: err.message });
      }
    }
  }

  return (
    <Modal title="Change password" onClose={onClose}>
      <form onSubmit={handleSubmit} noValidate className="space-y-4">
        {errors.form && <ErrorBanner>{errors.form}</ErrorBanner>}
        {/* Tells password managers which account the new password belongs to. */}
        <input type="text" autoComplete="username" value={user?.email ?? ''} readOnly hidden />
        <Field
          label="Current password"
          type="password"
          autoComplete="current-password"
          autoFocus
          value={current}
          onChange={(e) => setCurrent(e.target.value)}
          error={errors.current}
        />
        <Field
          label="New password"
          type="password"
          autoComplete="new-password"
          value={next}
          onChange={(e) => setNext(e.target.value)}
          error={errors.next}
          hint={`At least ${MIN_PASSWORD_LENGTH} characters.`}
        />
        <Field
          label="Confirm new password"
          type="password"
          autoComplete="new-password"
          value={confirm}
          onChange={(e) => setConfirm(e.target.value)}
          error={errors.confirm}
        />
        <p className="text-[11px] text-slate-500">Changing your password signs out your other devices.</p>
        <div className="flex justify-end gap-2 pt-2">
          <button
            type="button"
            onClick={onClose}
            className="px-4 py-2 text-xs font-semibold bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 rounded-lg transition"
          >
            Cancel
          </button>
          <button
            type="submit"
            disabled={saving}
            className="px-5 py-2 rounded-xl bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-xs font-semibold text-white shadow-lg shadow-indigo-600/20 transition"
          >
            {saving ? 'Saving…' : 'Change password'}
          </button>
        </div>
      </form>
    </Modal>
  );
}
