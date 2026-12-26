import type { ComponentProps, ReactNode } from 'react';

const VARIANTS = {
  ghost: 'text-text-muted not-disabled:hover:text-text',
  secondary: 'border bg-surface',
};

interface IconButtonProps extends ComponentProps<'button'> {
  /** Accessible name and tooltip. */
  label: string;
  icon: ReactNode;
  variant?: keyof typeof VARIANTS;
}

export function IconButton({ label, icon, variant = 'ghost', className = '', ...rest }: IconButtonProps) {
  return (
    <button
      type="button"
      {...rest}
      aria-label={label}
      title={label}
      className={`inline-flex size-11 shrink-0 items-center justify-center rounded-md transition-colors not-disabled:hover:bg-surface-hover disabled:cursor-not-allowed disabled:opacity-50 md:size-9 [&_svg]:size-5 ${VARIANTS[variant]} ${className}`}
    >
      <span aria-hidden>{icon}</span>
    </button>
  );
}
