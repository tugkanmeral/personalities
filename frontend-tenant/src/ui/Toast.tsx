import { createContext, type ReactNode, useCallback, useContext, useEffect, useState } from 'react';
import { CircleAlert, CircleCheck, X } from 'lucide-react';
import { IconButton } from './IconButton';

interface ToastMessage {
  kind: 'success' | 'error';
  text: string;
}

const SUCCESS_MS = 5000;

const ToastContext = createContext<((toast: ToastMessage) => void) | null>(null);

export function useToast() {
  const showToast = useContext(ToastContext);
  if (!showToast) throw new Error('useToast must be used inside ToastProvider.');
  return { showToast };
}

/** Shows one toast at a time; a new one replaces the old. */
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toast, setToast] = useState<(ToastMessage & { id: number }) | null>(null);

  const showToast = useCallback(
    (message: ToastMessage) => setToast((prev) => ({ ...message, id: (prev?.id ?? 0) + 1 })),
    []
  );
  const dismiss = useCallback(() => setToast(null), []);

  const card = toast && <ToastCard key={toast.id} toast={toast} onDismiss={dismiss} />;
  return (
    <ToastContext.Provider value={showToast}>
      {children}
      {/* Both regions exist from the start: screen readers only announce changes inside a known one. */}
      <div className="fixed inset-x-4 top-4 z-20 mx-auto max-w-sm md:top-auto md:right-6 md:bottom-6 md:left-auto md:w-96">
        <div role="status">{toast?.kind === 'success' && card}</div>
        <div role="alert">{toast?.kind === 'error' && card}</div>
      </div>
    </ToastContext.Provider>
  );
}

function ToastCard({ toast, onDismiss }: { toast: ToastMessage; onDismiss: () => void }) {
  const [hovered, setHovered] = useState(false);
  const [focused, setFocused] = useState(false);
  const isError = toast.kind === 'error';
  const stays = isError || hovered || focused;

  useEffect(() => {
    if (stays) return;
    const timer = setTimeout(onDismiss, SUCCESS_MS);
    return () => clearTimeout(timer);
  }, [stays, onDismiss]);

  const Icon = isError ? CircleAlert : CircleCheck;
  return (
    <div
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
      className="flex items-center gap-3 rounded-md border bg-surface py-1.5 pr-1.5 pl-4 text-sm shadow-popover"
    >
      <Icon aria-hidden className={`size-5 shrink-0 ${isError ? 'text-danger' : 'text-success'}`} />
      <p className="min-w-0 flex-1 py-1.5 wrap-anywhere">{toast.text}</p>
      <IconButton label="Dismiss" icon={<X />} onClick={onDismiss} />
    </div>
  );
}
