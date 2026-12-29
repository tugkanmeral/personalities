import type { RefObject } from 'react';
import { Search } from 'lucide-react';
import { Select } from '../ui/Select';

interface PersonaFiltersProps {
  query: string;
  onQueryChange: (query: string) => void;
  /** Without labels there is only the search. */
  labels: string[];
  /** Empty = all labels. */
  label: string;
  onLabelChange: (label: string) => void;
  searchRef?: RefObject<HTMLInputElement | null>;
}

export function PersonaFilters({ query, onQueryChange, labels, label, onLabelChange, searchRef }: PersonaFiltersProps) {
  return (
    <div className="flex flex-col gap-2 sm:flex-row">
      <div className="relative min-w-0 flex-1">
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
          onChange={(e) => onQueryChange(e.target.value)}
          className="h-11 w-full rounded-md border border-border-strong bg-surface pr-3 pl-10 text-base"
        />
      </div>
      {labels.length > 0 && (
        <div className="sm:w-56">
          <Select
            label="Label"
            labelHidden
            options={[{ value: '', label: 'All labels' }, ...labels.map((value) => ({ value, label: value }))]}
            value={labels.includes(label) ? label : ''}
            onChange={(e) => onLabelChange(e.target.value)}
          />
        </div>
      )}
    </div>
  );
}
