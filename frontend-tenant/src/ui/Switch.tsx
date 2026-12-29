import { Spinner } from './Spinner';

interface SwitchProps {
  checked: boolean;
  onToggle: () => void;
  /** Id of the visible name. */
  labelledBy: string;
  describedBy?: string;
  /** Ignores clicks but, unlike `disabled`, keeps the focus. */
  busy?: boolean;
}

export function Switch({ checked, onToggle, labelledBy, describedBy, busy }: SwitchProps) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-labelledby={labelledBy}
      aria-describedby={describedBy}
      aria-busy={busy || undefined}
      onClick={() => {
        if (!busy) onToggle();
      }}
      className="flex h-11 shrink-0 items-center gap-2.5 rounded-md px-2 text-sm font-medium transition-colors hover:bg-surface-hover aria-busy:cursor-progress"
    >
      <span className="flex w-6 justify-end">{busy ? <Spinner /> : checked ? 'On' : 'Off'}</span>
      <span
        className={`flex h-6 w-10 items-center rounded-full p-0.5 transition-colors ${checked ? 'bg-accent' : 'bg-border-strong'}`}
      >
        <span className={`size-5 rounded-full bg-surface transition-transform ${checked ? 'translate-x-4' : ''}`} />
      </span>
    </button>
  );
}
