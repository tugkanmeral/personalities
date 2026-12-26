import { Lock } from 'lucide-react';

export function ReadOnlyBadge({ canClone }: { canClone: boolean }) {
  return (
    <span
      className="text-[10px] px-2 py-0.5 rounded-md bg-amber-500/15 text-amber-300 border border-amber-500/30 inline-flex items-center gap-1"
      title={`Fixed package persona.${canClone ? ' Clone it to make an editable copy.' : ''}`}
    >
      <Lock className="w-2.5 h-2.5" />
      Package
    </span>
  );
}
