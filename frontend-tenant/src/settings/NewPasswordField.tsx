import { useState } from 'react';
import { generatePassword } from '@shared/password';
import { MIN_PASSWORD_LENGTH } from '@shared/validation';
import { Button } from '../ui/Button';
import { Field } from '../ui/Field';

interface NewPasswordFieldProps {
  label: string;
  value: string;
  onChange: (password: string) => void;
  error?: string;
}

/** A password for somebody else, who gets it from the manager. */
export function NewPasswordField({ label, value, onChange, error }: NewPasswordFieldProps) {
  const [isVisible, setIsVisible] = useState(false);
  return (
    <Field label={label} error={error} hint={`At least ${MIN_PASSWORD_LENGTH} characters.`}>
      {({ className, ...control }) => (
        <div className="flex flex-wrap gap-2">
          <input
            {...control}
            type={isVisible ? 'text' : 'password'}
            autoComplete="new-password"
            spellCheck={false}
            value={value}
            onChange={(e) => onChange(e.target.value)}
            className={`${className} h-11 min-w-48 flex-1`}
          />
          <Button className="h-11" onClick={() => setIsVisible(!isVisible)}>
            {isVisible ? 'Hide' : 'Show'}
          </Button>
          <Button
            className="h-11"
            onClick={() => {
              onChange(generatePassword());
              setIsVisible(true);
            }}
          >
            Generate
          </Button>
        </div>
      )}
    </Field>
  );
}
