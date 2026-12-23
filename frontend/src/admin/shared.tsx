import React, { useCallback, useEffect, useId, useRef, useState } from 'react';
import { apiJson, errorText, isAbortError } from '../api/client';
import { ErrorBanner, Modal } from '../components/ui';

export const MIN_PASSWORD_LENGTH = 10;

export const secondaryButtonClass =
  'px-4 py-2 text-xs font-semibold bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 rounded-lg transition';
export const primaryButtonClass =
  'flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-500 disabled:opacity-50 text-xs font-semibold text-white transition';
const inputClass =
  'w-full rounded-xl bg-slate-950 border border-slate-800 px-3.5 py-2 text-sm focus:outline-none focus:border-indigo-500 disabled:opacity-60';

// ================= DATA =================

export interface RemoteList<T> {
  /** null until the first successful load. */
  items: T[] | null;
  loading: boolean;
  error: string | null;
  reload: () => Promise<void>;
  /** Shows the entity a mutation returned, then reloads the list. */
  update: (change: (items: T[]) => T[]) => Promise<void>;
}

/** Loads a list; a newer load always replaces an older one that is still running. A null path loads nothing. */
export function useRemoteList<T>(path: string | null, tenantId?: null): RemoteList<T> {
  const [items, setItems] = useState<T[] | null>(null);
  const [loading, setLoading] = useState(path !== null);
  const [error, setError] = useState<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);

  const reload = useCallback(async () => {
    if (path === null) return;
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    setLoading(true);
    try {
      const list = await apiJson<T[]>(path, { tenantId, signal: controller.signal });
      if (controller.signal.aborted) return;
      setItems(list);
      setError(null);
    } catch (err) {
      if (!controller.signal.aborted && !isAbortError(err)) setError(errorText(err));
    } finally {
      if (controllerRef.current === controller) setLoading(false);
    }
  }, [path, tenantId]);

  const update = useCallback(
    (change: (items: T[]) => T[]) => {
      setItems((prev) => prev && change(prev));
      return reload();
    },
    [reload]
  );

  useEffect(() => {
    reload();
    return () => controllerRef.current?.abort();
  }, [reload]);

  return { items, loading, error, reload, update };
}

/** Keys with a running request: the state disables their controls, the ref stops a second click before the render. */
export function usePendingKeys() {
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());
  const pendingRef = useRef(new Set<string>());

  const run = useCallback(async (key: string, action: () => Promise<void>) => {
    if (pendingRef.current.has(key)) return;
    pendingRef.current.add(key);
    setPending(new Set(pendingRef.current));
    try {
      await action();
    } finally {
      pendingRef.current.delete(key);
      setPending(new Set(pendingRef.current));
    }
  }, []);

  return { pending, run };
}

// ================= LAYOUT =================

interface AdminCardProps {
  title: string;
  icon: React.ReactNode;
  hint?: string;
  action?: React.ReactNode;
  children: React.ReactNode;
}

export function AdminCard({ title, icon, hint, action, children }: AdminCardProps) {
  return (
    <section className="rounded-2xl border border-slate-800 bg-slate-900/50 p-5">
      <div className="flex items-start justify-between gap-4 mb-4">
        <div>
          <h3 className="flex items-center gap-2 text-sm font-semibold text-slate-200">
            {icon}
            {title}
          </h3>
          {hint && <p className="text-xs text-slate-400 mt-1">{hint}</p>}
        </div>
        {action}
      </div>
      {children}
    </section>
  );
}

interface ListStatesProps {
  /** null until loaded. */
  count: number | null;
  loading: boolean;
  error: string | null;
  onRetry: () => void;
  loadingText: string;
  emptyText: string;
  children: React.ReactNode;
}

/** Loading, error and empty states of one card. Rows that were already loaded stay visible. */
export function ListStates({ count, loading, error, onRetry, loadingText, emptyText, children }: ListStatesProps) {
  return (
    <div className="space-y-4">
      {error && (
        <ErrorBanner>
          <div className="flex items-center justify-between gap-3">
            <span>{error}</span>
            <button type="button" onClick={onRetry} disabled={loading} className={`${secondaryButtonClass} shrink-0`}>
              Retry
            </button>
          </div>
        </ErrorBanner>
      )}
      {count === null ? (
        !error && <p className="text-sm text-slate-500">{loadingText}</p>
      ) : count === 0 ? (
        <p className="text-sm text-slate-500">{emptyText}</p>
      ) : (
        <div className={`transition-opacity ${loading ? 'opacity-60' : ''}`}>{children}</div>
      )}
    </div>
  );
}

const BADGE_TONES = {
  indigo: 'bg-indigo-500/20 text-indigo-300 border-indigo-500/30',
  emerald: 'bg-emerald-500/15 text-emerald-300 border-emerald-500/30',
  amber: 'bg-amber-500/15 text-amber-300 border-amber-500/30',
  slate: 'bg-slate-800 text-slate-400 border-slate-700',
};

export function Badge({ tone, children }: { tone: keyof typeof BADGE_TONES; children: React.ReactNode }) {
  return (
    <span className={`text-[10px] px-2 py-0.5 rounded-full border font-medium whitespace-nowrap ${BADGE_TONES[tone]}`}>
      {children}
    </span>
  );
}

interface IconButtonProps {
  label: string;
  onClick: () => void;
  disabled?: boolean;
  /** Tooltip while disabled. */
  disabledReason?: string;
  danger?: boolean;
  children: React.ReactNode;
}

export function IconButton({ label, onClick, disabled, disabledReason, danger, children }: IconButtonProps) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      title={(disabled && disabledReason) || label}
      className={`p-1.5 rounded-lg text-slate-400 disabled:opacity-40 disabled:cursor-not-allowed transition ${
        danger ? 'enabled:hover:bg-red-950/60 enabled:hover:text-red-400' : 'enabled:hover:bg-slate-800 enabled:hover:text-slate-200'
      }`}
    >
      {children}
    </button>
  );
}

interface SwitchProps {
  checked: boolean;
  onToggle: () => void;
  label: string;
  disabled?: boolean;
}

export function Switch({ checked, onToggle, label, disabled }: SwitchProps) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      title={label}
      onClick={onToggle}
      disabled={disabled}
      className={`relative w-9 h-5 rounded-full shrink-0 transition disabled:opacity-50 ${
        checked ? 'bg-emerald-600' : 'bg-slate-700'
      }`}
    >
      <span
        className={`absolute top-0.5 left-0.5 w-4 h-4 rounded-full bg-white transition-transform ${
          checked ? 'translate-x-4' : ''
        }`}
      />
    </button>
  );
}

// ================= FORMS =================

interface FormModalProps {
  title: string;
  submitLabel: string;
  /** For deletions: red button. */
  danger?: boolean;
  onClose: () => void;
  /** Returns false to keep the dialog open without a request, e.g. to show field errors. */
  validate?: () => boolean;
  /** The dialog closes when this resolves; an error is shown inside and keeps the entered values. */
  onSubmit: () => Promise<void>;
  children: React.ReactNode;
}

export function FormModal({ title, submitLabel, danger, onClose, validate, onSubmit, children }: FormModalProps) {
  const [saving, setSaving] = useState(false);
  // The state follows only with the next render, too late for a second submit in the same moment.
  const savingRef = useRef(false);
  const [error, setError] = useState<string | null>(null);
  const formRef = useRef<HTMLFormElement | null>(null);
  const [rejectedSubmits, setRejectedSubmits] = useState(0);

  // In a long dialog the first invalid field may be scrolled out of view.
  useEffect(() => {
    if (rejectedSubmits === 0) return;
    const field = formRef.current?.querySelector<HTMLElement>('[aria-invalid="true"]');
    field?.focus({ preventScroll: true });
    field?.scrollIntoView({ block: 'center' });
  }, [rejectedSubmits]);

  // Closing while the request runs would hide its outcome.
  const close = () => {
    if (!saving) onClose();
  };

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault();
    if (savingRef.current) return;
    setError(null);
    if (validate && !validate()) {
      setRejectedSubmits((prev) => prev + 1);
      return;
    }
    savingRef.current = true;
    setSaving(true);
    try {
      await onSubmit();
    } catch (err) {
      savingRef.current = false;
      setSaving(false);
      if (!isAbortError(err)) setError(errorText(err));
      return;
    }
    onClose();
  }

  return (
    <Modal title={title} onClose={close}>
      <form ref={formRef} onSubmit={handleSubmit} noValidate className="space-y-4">
        {children}
        {error && <ErrorBanner>{error}</ErrorBanner>}
        <div className="flex justify-end gap-2 pt-2">
          <button type="button" onClick={close} disabled={saving} className={secondaryButtonClass}>
            Cancel
          </button>
          <button
            type="submit"
            disabled={saving}
            className={`px-5 py-2 rounded-xl disabled:opacity-50 text-xs font-semibold text-white shadow-lg transition ${
              danger
                ? 'bg-red-600 hover:bg-red-500 shadow-red-600/20'
                : 'bg-indigo-600 hover:bg-indigo-500 shadow-indigo-600/20'
            }`}
          >
            {saving ? (danger ? 'Deleting…' : 'Saving…') : submitLabel}
          </button>
        </div>
      </form>
    </Modal>
  );
}

interface SelectFieldProps extends React.SelectHTMLAttributes<HTMLSelectElement> {
  label: string;
  hint?: string;
}

export function SelectField({ label, hint, children, ...selectProps }: SelectFieldProps) {
  const id = useId();
  return (
    <div>
      <label htmlFor={id} className="block text-xs text-slate-400 mb-1">
        {label}
      </label>
      <select {...selectProps} id={id} className={inputClass}>
        {children}
      </select>
      {hint && <p className="text-[11px] mt-1 text-slate-500">{hint}</p>}
    </div>
  );
}

interface CheckboxFieldProps {
  label: React.ReactNode;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
  title?: string;
}

export function CheckboxField({ label, checked, onChange, disabled, title }: CheckboxFieldProps) {
  return (
    <label className="flex items-center gap-2 text-xs text-slate-300" title={title}>
      <input
        type="checkbox"
        checked={checked}
        onChange={(e) => onChange(e.target.checked)}
        disabled={disabled}
        className="h-4 w-4 accent-indigo-500 shrink-0"
      />
      {label}
    </label>
  );
}

/** Light check only; the server decides what a valid address is. */
export function emailError(email: string): string | undefined {
  return /^[^\s@]+@[^\s@]+$/.test(email.trim()) ? undefined : 'Enter a valid email address.';
}

export function passwordError(password: string): string | undefined {
  return password.length >= MIN_PASSWORD_LENGTH ? undefined : `Use at least ${MIN_PASSWORD_LENGTH} characters.`;
}

export function requiredError(value: string): string | undefined {
  return value.trim() ? undefined : 'This field is required.';
}

export function hasErrors(errors: object): boolean {
  return Object.values(errors).some(Boolean);
}
