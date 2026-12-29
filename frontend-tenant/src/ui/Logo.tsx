import { Brain } from 'lucide-react';

export function LogoTile({ size = 'md' }: { size?: 'md' | 'lg' }) {
  const large = size === 'lg';
  return (
    <span
      aria-hidden
      className={`flex shrink-0 items-center justify-center rounded-md bg-accent text-on-accent ${large ? 'size-12' : 'size-7'}`}
    >
      <Brain className={large ? 'size-7' : 'size-4.5'} />
    </span>
  );
}

export function Wordmark() {
  return (
    <span className="flex items-center gap-2.5 font-semibold tracking-tight">
      <LogoTile />
      PersonaLab
    </span>
  );
}
