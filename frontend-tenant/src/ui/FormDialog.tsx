import { type FormEvent, type ReactNode, useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { isAbortError } from '@shared/client';
import { hasErrors } from '@shared/validation';
import { Banner } from './Banner';
import { Button } from './Button';
import { Dialog } from './Dialog';
import { useToast } from './Toast';
import { useIsMounted } from './useIsMounted';

/** One text per field; `form` is for everything that belongs to no field. */
export type FormErrors<Field extends string> = { [K in Field | 'form']?: string };

interface FormDialogProps<Field extends string> {
  title: string;
  submitLabel: string;
  onClose: () => void;
  validate: () => FormErrors<Field>;
  /** The caller closes the dialog when this is done. */
  onSubmit: () => Promise<void>;
  errorsOf: (err: unknown) => FormErrors<Field>;
  children: (errors: FormErrors<Field>) => ReactNode;
}

export function FormDialog<Field extends string>({
  title,
  submitLabel,
  onClose,
  validate,
  onSubmit,
  errorsOf,
  children,
}: FormDialogProps<Field>) {
  const [busy, setBusy] = useState(false);
  const [isInvalid, setIsInvalid] = useState(false);
  const [refusal, setRefusal] = useState<FormErrors<Field>>({});
  const [failures, setFailures] = useState(0);
  const formId = useId();
  const formRef = useRef<HTMLFormElement>(null);
  const submitRef = useRef<HTMLButtonElement>(null);
  const runningRef = useRef(false);
  const isMountedRef = useIsMounted();
  const { showToast } = useToast();
  // After a failed check an error goes away as soon as its field is right.
  const errors = isInvalid ? validate() : refusal;

  useLayoutEffect(() => formRef.current!.querySelector<HTMLElement>('input:not([hidden])')?.focus(), []);

  useEffect(() => {
    if (failures === 0) return;
    const form = formRef.current!;
    form.querySelector('[role="alert"]')?.scrollIntoView({ block: 'nearest' });
    (form.querySelector<HTMLElement>('[aria-invalid="true"]') ?? submitRef.current)?.focus();
  }, [failures]);

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (runningRef.current) return;
    const invalid = hasErrors(validate());
    setIsInvalid(invalid);
    setRefusal({});
    if (invalid) {
      setFailures((n) => n + 1);
      return;
    }

    runningRef.current = true;
    setBusy(true);
    try {
      await onSubmit();
    } catch (err) {
      if (isAbortError(err)) return;
      const found = errorsOf(err);
      setRefusal(found);
      setFailures((n) => n + 1);
      if (!isMountedRef.current) showToast({ kind: 'error', text: `${title}: ${Object.values(found).find(Boolean)}` });
    } finally {
      runningRef.current = false;
      setBusy(false);
    }
  }

  return (
    <Dialog
      title={title}
      onClose={onClose}
      busy={busy}
      footer={
        <>
          <Button onClick={onClose} disabled={busy}>
            Cancel
          </Button>
          <Button ref={submitRef} type="submit" form={formId} variant="primary" loading={busy}>
            {submitLabel}
          </Button>
        </>
      }
    >
      <form ref={formRef} id={formId} noValidate inert={busy} onSubmit={submit} className="space-y-5">
        {errors.form && <Banner tone="danger">{errors.form}</Banner>}
        {children(errors)}
      </form>
    </Dialog>
  );
}
