import { type ReactNode, type RefObject, useId } from 'react';
import { X } from 'lucide-react';
import { IconButton } from './IconButton';
import { useModalDialog } from './useModalDialog';

const SIZES = { sm: 'max-w-md', md: 'max-w-2xl' };

interface DialogProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  size?: keyof typeof SIZES;
  /** Blocks closing while a request runs. */
  busy?: boolean;
  /** Defaults to the first focusable element. */
  initialFocusRef?: RefObject<HTMLElement | null>;
}

/** Open for as long as it is mounted. Show its errors inside: a toast behind a modal dialog cannot be reached. */
export function Dialog({ title, onClose, children, footer, size = 'sm', busy, initialFocusRef }: DialogProps) {
  const titleId = useId();
  const dialogProps = useModalDialog({ onClose, busy, initialFocusRef });

  return (
    <dialog
      {...dialogProps}
      aria-labelledby={titleId}
      className={`m-auto w-[calc(100%-2rem)] overflow-visible bg-transparent text-text backdrop:bg-overlay ${SIZES[size]}`}
    >
      <div className="flex max-h-[calc(100dvh-2rem)] flex-col rounded-lg border bg-surface shadow-dialog">
        <div className="flex items-start justify-between gap-3 pt-4 pr-3 pl-6">
          <h2 id={titleId} className="min-w-0 pt-1 text-lg font-semibold wrap-anywhere">
            {title}
          </h2>
          <IconButton label="Close" icon={<X />} onClick={onClose} disabled={busy} />
        </div>
        <div className="min-h-0 overflow-y-auto px-6 pt-2 pb-6">{children}</div>
        {footer && <div className="flex flex-wrap justify-end gap-2 border-t px-6 py-4">{footer}</div>}
      </div>
    </dialog>
  );
}
