import { type RefObject, useState } from 'react';
import { Button } from '../ui/Button';
import type { PersonaSummary } from './api';
import { filterPersonas, labelsOf } from './filter';
import { PersonaFilters } from './PersonaFilters';

interface PersonaPickerProps {
  personas: PersonaSummary[];
  selectedIds: string[];
  onChange: (ids: string[]) => void;
  searchRef?: RefObject<HTMLInputElement | null>;
  /** For a page with more below the list: adds the label filter and a button for all personas shown, and limits the height. */
  groupTools?: boolean;
}

export function PersonaPicker({ personas, selectedIds, onChange, searchRef, groupTools }: PersonaPickerProps) {
  const [query, setQuery] = useState('');
  const [label, setLabel] = useState('');
  const shown = filterPersonas(personas, query, label);
  const unselected = shown.filter((p) => !selectedIds.includes(p.id));

  function toggleShown() {
    if (unselected.length > 0) onChange([...selectedIds, ...unselected.map((p) => p.id)]);
    else onChange(selectedIds.filter((id) => !shown.some((p) => p.id === id)));
  }

  return (
    <div>
      <PersonaFilters
        query={query}
        onQueryChange={setQuery}
        labels={groupTools ? labelsOf(personas) : []}
        label={label}
        onLabelChange={setLabel}
        searchRef={searchRef}
      />
      {groupTools && shown.length > 0 && (
        <Button size="sm" variant="ghost" onClick={toggleShown} className="mt-2 -ml-3">
          {unselected.length > 0 ? `Select all ${shown.length} shown` : 'Clear all shown'}
        </Button>
      )}
      {shown.length === 0 && (
        <p className="py-10 text-center text-text-muted">No persona matches your search.</p>
      )}
      <ul
        aria-label="Personas"
        className={`grid gap-2 md:grid-cols-2 ${groupTools ? '-mx-1 mt-1 max-h-96 overflow-y-auto p-1' : 'mt-4'}`}
      >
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
