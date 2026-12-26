import { type KeyboardEvent, useEffect, useRef, useState } from 'react';
import { ChevronDown, UsersRound } from 'lucide-react';
import type { Participant } from './api';
import { nameList } from './text';

interface ResponderPickerProps {
  participants: Participant[];
  /** Empty = everyone. */
  chosenIds: string[];
  onChange: (ids: string[]) => void;
}

export function ResponderPicker({ participants, chosenIds, onChange }: ResponderPickerProps) {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const chosen = participants.filter((p) => chosenIds.includes(p.personaId));
  const everyone = chosen.length === 0 || chosen.length === participants.length;

  useEffect(() => {
    if (!open) return;
    const closeOutside = (e: Event) => {
      if (!rootRef.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('pointerdown', closeOutside);
    document.addEventListener('focusin', closeOutside);
    return () => {
      document.removeEventListener('pointerdown', closeOutside);
      document.removeEventListener('focusin', closeOutside);
    };
  }, [open]);

  function handleKeyDown(e: KeyboardEvent) {
    if (e.key !== 'Escape' || !open) return;
    e.preventDefault();
    buttonRef.current?.focus();
    setOpen(false);
  }

  return (
    // Focusable, so that pressing on a name keeps the focus inside instead of closing the list.
    <div ref={rootRef} tabIndex={-1} onKeyDown={handleKeyDown} className="relative min-w-0 outline-none">
      <button
        ref={buttonRef}
        type="button"
        aria-expanded={open}
        onClick={() => setOpen(!open)}
        className="flex h-11 max-w-full items-center gap-2 rounded-md px-2 text-sm text-text-muted transition-colors hover:bg-surface-hover hover:text-text aria-expanded:bg-surface-hover md:h-9"
      >
        <UsersRound aria-hidden className="size-4 shrink-0" />
        <span className="truncate">
          {everyone
            ? 'Everyone answers'
            : `${nameList(chosen.map((p) => p.name))} ${chosen.length === 1 ? 'answers' : 'answer'}`}
        </span>
        <ChevronDown aria-hidden className="size-4 shrink-0" />
      </button>
      {open && (
        <fieldset className="absolute bottom-full left-0 z-10 mb-2 max-h-[min(18rem,40dvh)] w-64 max-w-[80vw] overflow-y-auto rounded-md border bg-surface p-1.5 shadow-popover">
          <legend className="sr-only">Who answers?</legend>
          {participants.map(({ personaId, name, avatarEmoji }) => (
            <label
              key={personaId}
              className="flex min-h-11 cursor-pointer items-center gap-2.5 rounded-sm px-2.5 text-sm hover:bg-surface-hover md:min-h-9"
            >
              <input
                type="checkbox"
                className="size-4 shrink-0 accent-accent"
                checked={chosenIds.includes(personaId)}
                onChange={(e) =>
                  onChange(e.target.checked ? [...chosenIds, personaId] : chosenIds.filter((id) => id !== personaId))
                }
              />
              <span aria-hidden>{avatarEmoji}</span>
              <span className="min-w-0 py-1 wrap-anywhere">{name}</span>
            </label>
          ))}
          <p className="px-2.5 pt-1.5 pb-1 text-xs text-text-muted">If you choose nobody, everyone answers.</p>
        </fieldset>
      )}
    </div>
  );
}
