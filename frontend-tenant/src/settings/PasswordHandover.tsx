import { useLayoutEffect, useRef, useState } from 'react';
import { Check, Copy } from 'lucide-react';
import { Button } from '../ui/Button';
import { Dialog } from '../ui/Dialog';

interface PasswordHandoverProps {
  title: string;
  /** Something the manager should know besides. */
  note?: string;
  email: string;
  password: string;
  onDone: () => void;
}

/** Shows a new password once. Only "Done" closes it, because the password cannot be shown again. */
export function PasswordHandover({ title, note, email, password, onDone }: PasswordHandoverProps) {
  const [copied, setCopied] = useState<boolean | null>(null);
  const copyRef = useRef<HTMLButtonElement>(null);

  // A busy dialog takes the focus itself, so this has to come after it.
  useLayoutEffect(() => copyRef.current!.focus(), []);

  async function copy() {
    try {
      await navigator.clipboard.writeText(password);
      setCopied(true);
    } catch {
      // Not available on plain http, or refused by the browser.
      setCopied(false);
    }
  }

  return (
    <Dialog
      title={title}
      onClose={onDone}
      busy
      footer={
        <>
          <Button ref={copyRef} icon={copied ? <Check /> : <Copy />} onClick={copy}>
            {copied ? 'Copied' : 'Copy'}
          </Button>
          <Button variant="primary" onClick={onDone}>
            Done
          </Button>
        </>
      }
    >
      <div className="space-y-4 wrap-anywhere">
        {note && <p>{note}</p>}
        <dl className="space-y-3 rounded-md bg-surface-muted px-4 py-3 text-sm">
          <div>
            <dt className="text-text-muted">Email</dt>
            <dd className="select-all">{email}</dd>
          </div>
          <div>
            <dt className="text-text-muted">Password</dt>
            {/* Several blanks and one at the end belong to the password. */}
            <dd className="font-mono text-base whitespace-break-spaces select-all">{password}</dd>
          </div>
        </dl>
        <div className="text-sm">
          <p className="text-text-muted">This password is not shown again. Copy it and pass it on safely.</p>
          <p role="status" className={copied === false ? 'mt-2 text-danger' : 'sr-only'}>
            {copied && 'Copied'}
            {copied === false && 'Could not copy. Select the password and copy it by hand.'}
          </p>
        </div>
      </div>
    </Dialog>
  );
}
