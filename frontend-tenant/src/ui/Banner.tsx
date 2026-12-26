import type { ReactNode } from 'react';
import { CircleAlert, Info, TriangleAlert } from 'lucide-react';

const TONES = {
  info: { box: 'bg-surface-muted', icon: 'text-text-muted', Icon: Info },
  warning: { box: 'bg-warning-soft', icon: 'text-warning', Icon: TriangleAlert },
  danger: { box: 'bg-danger-soft', icon: 'text-danger', Icon: CircleAlert },
};

interface BannerProps {
  tone: keyof typeof TONES;
  children: ReactNode;
  action?: ReactNode;
}

export function Banner({ tone, children, action }: BannerProps) {
  const { box, icon, Icon } = TONES[tone];
  return (
    <div
      role={tone === 'danger' ? 'alert' : 'status'}
      className={`flex flex-wrap items-center gap-3 rounded-md px-4 py-3 text-sm ${box}`}
    >
      <div className="flex min-w-0 flex-1 basis-48 gap-2.5">
        <Icon aria-hidden className={`mt-0.5 size-4 shrink-0 ${icon}`} />
        <div className="min-w-0 wrap-anywhere">{children}</div>
      </div>
      {action}
    </div>
  );
}
