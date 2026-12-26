import type { ComponentProps } from 'react';
import { Field, type FieldProps } from './Field';

export function TextField({ id, label, error, hint, className = '', ...rest }: FieldProps & ComponentProps<'input'>) {
  return (
    <Field id={id} label={label} error={error} hint={hint}>
      {(control) => <input {...rest} {...control} className={`${control.className} ${className}`} />}
    </Field>
  );
}
