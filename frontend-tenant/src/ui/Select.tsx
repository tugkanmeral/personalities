import type { ComponentProps } from 'react';
import { ChevronDown } from 'lucide-react';
import { Field, type FieldProps } from './Field';

interface SelectProps extends FieldProps, Omit<ComponentProps<'select'>, 'children'> {
  options: { value: string; label: string; disabled?: boolean }[];
}

export function Select({ id, label, error, hint, labelHidden, options, className = '', ...rest }: SelectProps) {
  return (
    <Field id={id} label={label} error={error} hint={hint} labelHidden={labelHidden}>
      {(control) => (
        <div className="relative">
          <select {...rest} {...control} className={`${control.className} h-11 appearance-none truncate pr-10 ${className}`}>
            {options.map((option) => (
              <option key={option.value} value={option.value} disabled={option.disabled}>
                {option.label}
              </option>
            ))}
          </select>
          <ChevronDown
            aria-hidden
            className="pointer-events-none absolute top-1/2 right-3 size-4 -translate-y-1/2 text-text-muted"
          />
        </div>
      )}
    </Field>
  );
}
