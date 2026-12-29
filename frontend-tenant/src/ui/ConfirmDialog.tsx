import { type ReactNode, useRef, useState } from 'react';
import { errorText as defaultErrorText, isAbortError } from '@shared/client';
import { Banner } from './Banner';
import { Button } from './Button';
import { Dialog } from './Dialog';
import { useToast } from './Toast';
import { useIsMounted } from './useIsMounted';

interface ConfirmDialogProps {
  title: string;
  children: ReactNode;
  confirmLabel: string;
  /** The dialog closes when this is done and shows the error if it throws. */
  onConfirm: () => Promise<void>;
  onClose: () => void;
  errorText?: (err: unknown) => string;
}

export function ConfirmDialog({
  title,
  children,
  confirmLabel,
  onConfirm,
  onClose,
  errorText = defaultErrorText,
}: ConfirmDialogProps) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const isMountedRef = useIsMounted();
  const { showToast } = useToast();

  async function confirm() {
    setBusy(true);
    setError(null);
    try {
      await onConfirm();
      onClose();
    } catch (err) {
      setError(errorText(err));
      setBusy(false);
      // The page was left with the Back button.
      if (!isMountedRef.current && !isAbortError(err)) {
        showToast({ kind: 'error', text: `${confirmLabel}: ${errorText(err)}` });
      }
    }
  }

  return (
    <Dialog
      title={title}
      onClose={onClose}
      busy={busy}
      initialFocusRef={cancelRef}
      footer={
        <>
          <Button ref={cancelRef} onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button variant="danger" onClick={confirm} loading={busy}>
            {confirmLabel}
          </Button>
        </>
      }
    >
      <div className="wrap-anywhere">{children}</div>
      {error && (
        <div className="mt-4">
          <Banner tone="danger">{error}</Banner>
        </div>
      )}
    </Dialog>
  );
}
