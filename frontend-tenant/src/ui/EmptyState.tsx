import type { ReactNode } from 'react';

interface EmptyStateProps {
  icon?: ReactNode;
  title: string;
  text?: string;
  action?: ReactNode;
  headingLevel?: 1 | 2;
}

export function EmptyState({ icon, title, text, action, headingLevel = 2 }: EmptyStateProps) {
  const Heading = headingLevel === 1 ? 'h1' : 'h2';
  return (
    <div className="flex flex-col items-center px-4 py-8 text-center">
      {icon && (
        <span
          aria-hidden
          className="mb-4 flex size-12 items-center justify-center rounded-full bg-surface-muted text-text-muted [&_svg]:size-5"
        >
          {icon}
        </span>
      )}
      <Heading className="text-lg text-balance font-semibold">{title}</Heading>
      {text && <p className="mt-1 max-w-sm text-balance text-text-muted">{text}</p>}
      {action && <div className="mt-5">{action}</div>}
    </div>
  );
}
