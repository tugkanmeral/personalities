import { Info } from 'lucide-react';

/** Memories are shared with the whole workspace, so everyone who writes to a persona is told. */
export function MemoryNote() {
  return (
    <p className="flex gap-2 text-xs text-text-muted">
      <Info aria-hidden className="mt-px size-3.5 shrink-0" />
      Only you can open your chats. Personas remember what you tell them, and everyone in your workspace can see
      those memories.
    </p>
  );
}
