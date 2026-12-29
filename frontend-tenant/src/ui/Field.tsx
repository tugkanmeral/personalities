import { type ReactNode, useId } from 'react';

export interface FieldProps {
  label: string;
  error?: string;
  hint?: string;
  /** For screen readers only, where the control explains itself. */
  labelHidden?: boolean;
}

interface ControlProps {
  id: string;
  'aria-invalid'?: true;
  'aria-describedby'?: string;
  className: string;
}

/** Label, hint and error around one control. */
export function Field({
  id: givenId,
  label,
  error,
  hint,
  labelHidden,
  children,
}: FieldProps & { id?: string; children: (control: ControlProps) => ReactNode }) {
  const generatedId = useId();
  const id = givenId ?? generatedId;
  const noteId = `${id}-note`;
  const note = error || hint;
  return (
    <div>
      <label htmlFor={id} className={labelHidden ? 'sr-only' : 'mb-1.5 block text-sm font-medium wrap-anywhere'}>
        {label}
      </label>
      {children({
        id,
        'aria-invalid': error ? true : undefined,
        'aria-describedby': note ? noteId : undefined,
        className: `block w-full rounded-md border bg-surface px-3 text-base disabled:cursor-not-allowed disabled:opacity-50 ${
          error ? 'border-danger' : 'border-border-strong'
        }`,
      })}
      {note && (
        <p id={noteId} className={`mt-1.5 text-sm ${error ? 'text-danger' : 'text-text-muted'}`}>
          {note}
        </p>
      )}
    </div>
  );
}
