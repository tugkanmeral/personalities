import type { MouseEvent, RefObject } from 'react';
import { X } from 'lucide-react';
import type { PersonaSummary } from './api';

interface SelectedPersonasProps {
  personas: PersonaSummary[];
  onRemove: (id: string) => void;
  /** Gets the focus when the last one is removed. */
  fallbackRef: RefObject<HTMLElement | null>;
}

/** The selection of the picker as chips. */
export function SelectedPersonas({ personas, onRemove, fallbackRef }: SelectedPersonasProps) {
  function remove(id: string, e: MouseEvent<HTMLButtonElement>) {
    // The button disappears, so the focus goes to the next one.
    const chip = e.currentTarget.parentElement!;
    const neighbour = (chip.nextElementSibling ?? chip.previousElementSibling)?.querySelector('button');
    (neighbour ?? fallbackRef.current)?.focus();
    onRemove(id);
  }

  if (personas.length === 0) return null;
  return (
    <ul aria-label="Selected personas" className="flex max-h-28 flex-wrap gap-2 overflow-y-auto">
      {personas.map(({ id, name, avatarEmoji }) => (
        <li key={id} className="flex max-w-full items-center rounded-full border bg-surface pl-3 text-sm">
          <span aria-hidden className="mr-1.5">
            {avatarEmoji}
          </span>
          <span className="truncate">{name}</span>
          <button
            type="button"
            aria-label={`Remove ${name}`}
            onClick={(e) => remove(id, e)}
            className="flex size-11 shrink-0 items-center justify-center rounded-full text-text-muted hover:text-text md:size-9"
          >
            <X aria-hidden className="size-4" />
          </button>
        </li>
      ))}
    </ul>
  );
}
