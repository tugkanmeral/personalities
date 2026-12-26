import { useState } from 'react';
import { toKebabCase } from '@shared/text';
import { PersonaPackage } from '@shared/types';

interface LabelsFieldProps {
  labels: string[];
  onChange: (labels: string[]) => void;
  /** Set for global personas: a label is then picked from the packages. null while they are loading. */
  packages?: PersonaPackage[] | null;
}

/** Persona group labels. A package is the set of global personas that carry its key as a label. */
export function LabelsField({ labels, onChange, packages }: LabelsFieldProps) {
  const [input, setInput] = useState('');
  const picksPackages = packages !== undefined;

  function add(label: string) {
    if (label && !labels.includes(label)) onChange([...labels, label]);
  }

  function addTyped() {
    add(toKebabCase(input));
    setInput('');
  }

  const inAnyPackage = !packages || labels.some((label) => packages.some((p) => p.key === label));

  return (
    <div>
      <label className="block text-xs text-slate-400 mb-1">
        {picksPackages ? 'Packages (Group Labels)' : 'Group Labels'}
      </label>
      {labels.length > 0 && (
        <div className="flex flex-wrap gap-1.5 mb-2">
          {labels.map((label) => (
            <span
              key={label}
              className="inline-flex items-center gap-1.5 text-xs px-2.5 py-1 rounded-lg bg-sky-500/15 text-sky-300 border border-sky-500/30"
            >
              #{label}
              <button
                type="button"
                onClick={() => onChange(labels.filter((l) => l !== label))}
                aria-label={`Remove label ${label}`}
                className="text-slate-400 hover:text-red-400"
              >
                ×
              </button>
            </span>
          ))}
        </div>
      )}
      {picksPackages ? (
        <select
          value=""
          onChange={(e) => add(e.target.value)}
          aria-label="Add to package"
          className="w-full rounded-xl bg-slate-950 border border-slate-800 px-3 py-2 text-sm"
        >
          <option value="">{packages ? 'Add to package...' : 'Loading packages...'}</option>
          {(packages ?? [])
            .filter((p) => !labels.includes(p.key))
            .map((p) => (
              <option key={p.key} value={p.key}>
                {p.displayName} (#{p.key}){p.isPublished ? '' : ' – unpublished'}
              </option>
            ))}
        </select>
      ) : (
        <div className="flex gap-2">
          <input
            type="text"
            value={input}
            onChange={(e) => setInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                addTyped();
              }
            }}
            aria-label="New label"
            placeholder="Add a label and press Enter..."
            className="flex-1 rounded-xl bg-slate-950 border border-slate-800 px-3 py-1.5 text-xs"
          />
          <button type="button" onClick={addTyped} className="px-3 py-1.5 rounded-xl bg-slate-800 text-xs">
            Add
          </button>
        </div>
      )}
      {!inAnyPackage && (
        <p className="text-[11px] mt-1 text-amber-300">Without a package, tenants cannot see this persona.</p>
      )}
    </div>
  );
}
