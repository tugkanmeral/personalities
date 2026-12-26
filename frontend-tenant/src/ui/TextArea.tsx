import type { ComponentProps } from 'react';
import { Field, type FieldProps } from './Field';

type TextAreaProps = FieldProps & ComponentProps<'textarea'>;

export function TextArea({ id, label, error, hint, labelHidden, className = '', ...rest }: TextAreaProps) {
  return (
    <Field id={id} label={label} error={error} hint={hint} labelHidden={labelHidden}>
      {(control) => (
        <textarea rows={3} {...rest} {...control} className={`${control.className} resize-y py-2.5 ${className}`} />
      )}
    </Field>
  );
}
