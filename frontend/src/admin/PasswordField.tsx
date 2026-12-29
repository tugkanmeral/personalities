import { useState } from 'react';
import { Copy, Eye, EyeOff, KeyRound } from 'lucide-react';
import { generatePassword } from '@shared/password';
import { MIN_PASSWORD_LENGTH } from '@shared/validation';
import { Field } from '../components/ui';

interface PasswordFieldProps {
  label: string;
  value: string;
  onChange: (value: string) => void;
  error?: string;
}

/** For passwords an admin hands over to someone else, so it can generate, show and copy them. */
export function PasswordField({ label, value, onChange, error }: PasswordFieldProps) {
  const [visible, setVisible] = useState(false);
  const [copyState, setCopyState] = useState<'idle' | 'copied' | 'failed'>('idle');

  function change(next: string) {
    setCopyState('idle');
    onChange(next);
  }

  async function copy() {
    try {
      // Not available on a plain-http address.
      await navigator.clipboard.writeText(value);
      setCopyState('copied');
    } catch {
      setVisible(true);
      setCopyState('failed');
    }
  }

  const buttonClass =
    'flex items-center gap-1 px-2.5 py-1 rounded-lg bg-slate-800 hover:bg-slate-700 disabled:opacity-40 text-[11px] text-slate-300 transition';

  return (
    <div className="space-y-2">
      <Field
        label={label}
        type={visible ? 'text' : 'password'}
        autoComplete="new-password"
        spellCheck={false}
        value={value}
        onChange={(e) => change(e.target.value)}
        error={error}
        hint={`At least ${MIN_PASSWORD_LENGTH} characters. It is not shown again, so copy it before you save.`}
      />
      <div className="flex items-center gap-2">
        <button
          type="button"
          onClick={() => {
            change(generatePassword());
            setVisible(true);
          }}
          className={buttonClass}
        >
          <KeyRound className="w-3 h-3" />
          Generate
        </button>
        <button type="button" onClick={() => setVisible((prev) => !prev)} className={buttonClass}>
          {visible ? <EyeOff className="w-3 h-3" /> : <Eye className="w-3 h-3" />}
          {visible ? 'Hide' : 'Show'}
        </button>
        <button type="button" onClick={copy} disabled={!value} className={buttonClass}>
          <Copy className="w-3 h-3" />
          {copyState === 'copied' ? 'Copied' : 'Copy'}
        </button>
        {copyState === 'failed' && (
          <span className="text-[11px] text-amber-300">Could not copy. Select the text instead.</span>
        )}
      </div>
    </div>
  );
}
