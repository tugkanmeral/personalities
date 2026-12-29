import type { ComponentProps, ReactNode } from 'react';

const VARIANTS = {
  ghost: 'text-text-muted not-disabled:hover:bg-surface-hover not-disabled:hover:text-text',
  secondary: 'border bg-surface not-disabled:hover:bg-surface-hover',
  primary: 'bg-accent text-on-accent not-disabled:hover:bg-accent-hover',
};
const ICON_SIZES = { sm: '[&_svg]:size-4', md: '[&_svg]:size-5' };

interface IconButtonProps extends ComponentProps<'button'> {
  /** Accessible name and tooltip. */
  label: string;
  icon: ReactNode;
  variant?: keyof typeof VARIANTS;
  iconSize?: keyof typeof ICON_SIZES;
}

export function IconButton({
  label,
  icon,
  variant = 'ghost',
  iconSize = 'md',
  className = '',
  ...rest
}: IconButtonProps) {
  return (
    <button
      type="button"
      {...rest}
      aria-label={label}
      title={label}
      className={`inline-flex size-11 shrink-0 items-center justify-center rounded-md transition-colors disabled:cursor-not-allowed disabled:opacity-50 md:size-9 ${ICON_SIZES[iconSize]} ${VARIANTS[variant]} ${className}`}
    >
      <span aria-hidden>{icon}</span>
    </button>
  );
}
