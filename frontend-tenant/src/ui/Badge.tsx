import type { ReactNode } from 'react';

const TONES = {
  neutral: 'bg-surface-muted text-text-muted',
  accent: 'bg-accent-soft text-accent',
  success: 'bg-success-soft text-success',
  warning: 'bg-warning-soft text-warning',
  danger: 'bg-danger-soft text-danger',
};

/** The text must carry the meaning, never the colour alone. */
export function Badge({ tone, children }: { tone: keyof typeof TONES; children: ReactNode }) {
  return (
    <span className={`inline-block max-w-full rounded-sm px-2 py-0.5 text-xs font-medium wrap-anywhere ${TONES[tone]}`}>
      {children}
    </span>
  );
}
