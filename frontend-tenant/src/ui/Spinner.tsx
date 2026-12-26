import { LoaderCircle } from 'lucide-react';

interface SpinnerProps {
  /** Visible text; without it the spinner is only decoration. */
  label?: string;
  size?: 'sm' | 'md';
}

export function Spinner({ label, size = 'sm' }: SpinnerProps) {
  const icon = <LoaderCircle aria-hidden className={`shrink-0 animate-spin ${size === 'sm' ? 'size-4' : 'size-6'}`} />;
  if (!label) return icon;
  return (
    <span role="status" className="inline-flex items-center gap-2 text-sm text-text-muted">
      {icon}
      {label}
    </span>
  );
}
