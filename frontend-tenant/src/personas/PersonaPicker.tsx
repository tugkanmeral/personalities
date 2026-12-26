import { type RefObject, useState } from 'react';
import { Search } from 'lucide-react';
import type { PersonaSummary } from './api';
import { matchesSearch } from './search';

interface PersonaPickerProps {
  personas: PersonaSummary[];
  selectedIds: string[];
  onChange: (ids: string[]) => void;
  searchRef?: RefObject<HTMLInputElement | null>;
}

export function PersonaPicker({ personas, selectedIds, onChange, searchRef }: PersonaPickerProps) {
  const [query, setQuery] = useState('');
  const shown = personas.filter((p) => matchesSearch(p, query));

  return (
    <div>
      <div className="relative">
        <Search
          aria-hidden
          className="pointer-events-none absolute top-1/2 left-3.5 size-4 -translate-y-1/2 text-text-muted"
        />
        <input
          ref={searchRef}
          type="search"
          aria-label="Search personas"
          placeholder="Search personas"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          className="h-11 w-full rounded-md border border-border-strong bg-surface pr-3 pl-10 text-base"
        />
      </div>
      {shown.length === 0 && (
        <p className="py-10 text-center text-text-muted">No persona matches your search.</p>
      )}
      <ul aria-label="Personas" className="mt-4 grid gap-2 md:grid-cols-2">
        {shown.map(({ id, name, avatarEmoji, summaryTagline }) => (
          <li key={id} className="min-w-0">
            <label className="flex h-full min-h-14 cursor-pointer items-center gap-3 rounded-md border bg-surface px-3.5 py-2.5 transition-colors hover:bg-surface-hover has-checked:border-accent has-checked:bg-accent-soft">
              <span aria-hidden className="shrink-0 text-2xl">
                {avatarEmoji}
              </span>
              <span className="min-w-0 flex-1">
                <span className="block truncate text-sm font-medium">{name}</span>
                <span className="block truncate text-sm text-text-muted">{summaryTagline}</span>
              </span>
              <input
                type="checkbox"
                className="size-4 shrink-0 accent-accent"
                checked={selectedIds.includes(id)}
                onChange={(e) =>
                  onChange(e.target.checked ? [...selectedIds, id] : selectedIds.filter((other) => other !== id))
                }
              />
            </label>
          </li>
        ))}
      </ul>
    </div>
  );
}
