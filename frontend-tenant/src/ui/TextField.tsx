import type { ComponentProps } from 'react';
import { Field, type FieldProps } from './Field';

export function TextField({ id, label, error, hint, labelHidden, className = '', ...rest }: FieldProps & ComponentProps<'input'>) {
  return (
    <Field id={id} label={label} error={error} hint={hint} labelHidden={labelHidden}>
      {(control) => <input {...rest} {...control} className={`${control.className} h-11 ${className}`} />}
    </Field>
  );
}
