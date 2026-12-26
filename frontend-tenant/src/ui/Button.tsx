import type { ComponentProps, ReactNode } from 'react';
import { Spinner } from './Spinner';

const VARIANTS = {
  primary: 'bg-accent text-on-accent not-disabled:hover:bg-accent-hover',
  secondary: 'border bg-surface not-disabled:hover:bg-surface-hover',
  ghost: 'not-disabled:hover:bg-surface-hover',
  danger: 'bg-danger text-on-accent not-disabled:hover:bg-danger-hover',
};
/** On phones all are high enough for a finger. */
const SIZES = { sm: 'h-9 px-3 max-md:h-11', md: 'h-10 px-4 max-md:h-11' };

/** Also for links that look like a button. */
export function buttonClass(variant: keyof typeof VARIANTS = 'secondary', size: keyof typeof SIZES = 'md') {
  return `inline-flex shrink-0 items-center justify-center gap-2 rounded-md text-sm font-medium whitespace-nowrap transition-colors disabled:cursor-not-allowed disabled:opacity-50 [&_svg]:size-4 [&_svg]:shrink-0 ${VARIANTS[variant]} ${SIZES[size]}`;
}

interface ButtonProps extends ComponentProps<'button'> {
  variant?: keyof typeof VARIANTS;
  size?: keyof typeof SIZES;
  loading?: boolean;
  icon?: ReactNode;
}

export function Button({ variant, size, loading, icon, disabled, className = '', children, ...rest }: ButtonProps) {
  return (
    <button
      type="button"
      {...rest}
      disabled={disabled || loading}
      aria-busy={loading || undefined}
      className={`${buttonClass(variant, size)} ${className}`}
    >
      {loading ? <Spinner /> : icon && <span aria-hidden>{icon}</span>}
      {children}
    </button>
  );
}
