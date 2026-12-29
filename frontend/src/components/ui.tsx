import React, { useEffect, useId, useRef } from 'react';
import { createPortal } from 'react-dom';
import { AlertCircle, Brain, CheckCircle2 } from 'lucide-react';

export interface Notice {
  kind: 'error' | 'success';
  text: string;
  /** Only the login page shows it. */
  link?: { href: string; label: string };
  /** The chat it is about; the next message in that chat makes it outdated. */
  chatId?: string;
}

const SUCCESS_NOTICE_MS = 4000;

export function LogoTile() {
  return (
    <div className="w-10 h-10 rounded-xl bg-gradient-to-br from-indigo-500 to-purple-600 flex items-center justify-center shadow-lg shadow-indigo-500/20 shrink-0">
      <Brain className="w-6 h-6 text-white" />
    </div>
  );
}

interface ModalProps {
  title: string;
  onClose: () => void;
  children: React.ReactNode;
}

/** Rendered into document.body: the header's backdrop blur would otherwise confine a fixed overlay to it. */
export function Modal({ title, onClose, children }: ModalProps) {
  const titleId = useId();
  const onCloseRef = useRef(onClose);
  onCloseRef.current = onClose;

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onCloseRef.current();
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, []);

  return createPortal(
    <div
      className="fixed inset-0 bg-black/75 backdrop-blur-sm z-50 flex items-center justify-center p-4 text-slate-100"
      // mousedown, so that dragging a text selection out of an input does not close the dialog
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className="bg-slate-900 border border-slate-700 rounded-2xl max-w-lg w-full max-h-full overflow-y-auto p-6 space-y-5"
      >
        <div className="flex items-center justify-between gap-3 border-b border-slate-800 pb-3">
          <h3 id={titleId} className="min-w-0 font-bold text-base wrap-anywhere">
            {title}
          </h3>
          <button type="button" onClick={onClose} className="text-xs text-slate-400 hover:text-white">
            Close
          </button>
        </div>
        {children}
      </div>
    </div>,
    document.body
  );
}

export function ErrorBanner({ children }: { children: React.ReactNode }) {
  return (
    <div role="alert" className="text-sm px-4 py-3 rounded-xl border border-red-500/40 bg-red-500/10 text-red-200">
      {children}
    </div>
  );
}

interface FieldProps extends React.InputHTMLAttributes<HTMLInputElement> {
  label: string;
  error?: string | null;
  hint?: string;
}

export function Field({ label, error, hint, ...inputProps }: FieldProps) {
  const generatedId = useId();
  const id = inputProps.id ?? generatedId;
  const noteId = `${id}-note`;
  return (
    <div>
      <label htmlFor={id} className="block text-xs text-slate-400 mb-1">
        {label}
      </label>
      <input
        {...inputProps}
        id={id}
        aria-invalid={error ? true : undefined}
        aria-describedby={error || hint ? noteId : undefined}
        className={`w-full rounded-xl bg-slate-950 border px-3.5 py-2 text-sm focus:outline-none focus:border-indigo-500 ${
          error ? 'border-red-500/60' : 'border-slate-800'
        }`}
      />
      {(error || hint) && (
        <p id={noteId} className={`text-[11px] mt-1 ${error ? 'text-red-300' : 'text-slate-500'}`}>
          {error || hint}
        </p>
      )}
    </div>
  );
}

/** Toast card; the caller positions it. Success messages dismiss themselves, errors stay until closed. */
export function NoticeToast({ notice, onDismiss }: { notice: Notice; onDismiss: () => void }) {
  const isError = notice.kind === 'error';
  const onDismissRef = useRef(onDismiss);
  onDismissRef.current = onDismiss;

  useEffect(() => {
    if (notice.kind === 'error') return;
    const timer = setTimeout(() => onDismissRef.current(), SUCCESS_NOTICE_MS);
    return () => clearTimeout(timer);
  }, [notice]);

  return (
    <div
      role={isError ? 'alert' : 'status'}
      className={`bg-slate-900/95 backdrop-blur-md border rounded-2xl p-4 shadow-2xl shadow-black/70 text-xs flex items-start gap-2.5 ${
        isError ? 'border-red-500/60 text-red-200' : 'border-emerald-500/60 text-emerald-200'
      }`}
    >
      {isError ? <AlertCircle className="w-4 h-4 shrink-0" /> : <CheckCircle2 className="w-4 h-4 shrink-0" />}
      <p className="flex-1 leading-relaxed">{notice.text}</p>
      <button
        type="button"
        onClick={onDismiss}
        className="text-slate-400 hover:text-white px-1.5 text-sm font-bold"
        title="Dismiss"
      >
        ×
      </button>
    </div>
  );
}

/** Closes a dropdown on an outside click or Escape. */
export function useDismiss(ref: React.RefObject<HTMLElement | null>, open: boolean, onDismiss: () => void) {
  const onDismissRef = useRef(onDismiss);
  onDismissRef.current = onDismiss;

  useEffect(() => {
    if (!open) return;
    const onMouseDown = (e: MouseEvent) => {
      if (!ref.current?.contains(e.target as Node)) onDismissRef.current();
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onDismissRef.current();
    };
    document.addEventListener('mousedown', onMouseDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('mousedown', onMouseDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [ref, open]);
}
