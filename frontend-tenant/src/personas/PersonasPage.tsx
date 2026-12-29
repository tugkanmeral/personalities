import { useEffect, useState } from 'react';
import { ChevronRight, Plus } from 'lucide-react';
import { plural } from '@shared/text';
import { Link, useNavigationType, useSearchParams } from 'react-router';
import { useSession } from '../session/SessionProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Badge } from '../ui/Badge';
import { Button, buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { Spinner } from '../ui/Spinner';
import { TryAgainButton } from '../ui/TryAgainButton';
import type { Persona } from './api';
import { filterPersonas, labelsOf } from './filter';
import { NoPersonas } from './NoPersonas';
import { PersonaFilters } from './PersonaFilters';
import { usePersonas } from './PersonasProvider';

export function PersonasPage() {
  usePageTitle('Personas');
  const { state, store } = usePersonas();
  const { hasPermission } = useSession();
  useEffect(() => store.refresh(), [store]);

  return (
    <div className="mx-auto max-w-4xl px-4 py-8 md:px-8">
      <div className="mb-6 flex min-h-10 items-center justify-between gap-3">
        <h1 className="text-xl font-semibold tracking-tight">Personas</h1>
        {hasPermission('personas:write') && (
          <Link to="/personas/new" className={buttonClass('primary')}>
            <Plus aria-hidden />
            New persona
          </Link>
        )}
      </div>
      {state.status === 'ready' && state.items.length > 0 ? (
        <PersonaList personas={state.items} />
      ) : state.status === 'ready' ? (
        <NoPersonas headingLevel={2} onPersonasPage />
      ) : state.status === 'error' || state.status === 'forbidden' ? (
        <EmptyState
          title="Could not load the personas."
          text={state.error}
          action={<TryAgainButton onClick={() => store.reload()} />}
        />
      ) : (
        <div className="flex justify-center py-16 text-text-muted">
          <Spinner size="md" />
        </div>
      )}
    </div>
  );
}

function PersonaList({ personas }: { personas: Persona[] }) {
  const { hasPermission } = useSession();
  const [filter, setFilter] = useFilterInUrl();
  const shown = filterPersonas(personas, filter.q, filter.label);
  // To others it means nothing where a persona comes from.
  const showsOrigin = hasPermission('personas:write') || hasPermission('personas:clone');

  return (
    <>
      <PersonaFilters
        query={filter.q}
        onQueryChange={(q) => setFilter({ ...filter, q })}
        labels={labelsOf(personas)}
        label={filter.label}
        onLabelChange={(label) => setFilter({ ...filter, label })}
      />
      <p role="status" className="mt-4 mb-2 text-sm text-text-muted">
        {shown.length < personas.length
          ? `${shown.length} of ${plural(personas.length, 'persona')}`
          : plural(personas.length, 'persona')}
      </p>
      {shown.length === 0 ? (
        <EmptyState
          title="No persona matches."
          action={<Button onClick={() => setFilter({ q: '', label: '' })}>Clear filters</Button>}
        />
      ) : (
        <ul aria-label="Personas" className="divide-y overflow-hidden rounded-lg border bg-surface shadow-card">
          {shown.map(({ id, name, avatarEmoji, summaryTagline, labels, scope }) => (
            <li key={id}>
              <Link
                to={`/personas/${id}`}
                className="flex min-h-16 items-center gap-3 px-4 py-3 transition-colors hover:bg-surface-hover focus-visible:-outline-offset-2"
              >
                <span aria-hidden className="shrink-0 text-2xl">
                  {avatarEmoji}
                </span>
                <span className="min-w-0 flex-1">
                  <span className="block truncate text-sm font-medium">{name}</span>
                  <span className="block truncate text-sm text-text-muted">{summaryTagline}</span>
                </span>
                <span className="hidden max-w-2/5 flex-wrap justify-end gap-1.5 md:flex">
                  {labels.map((label) => (
                    <Badge key={label} tone="neutral">
                      {label}
                    </Badge>
                  ))}
                </span>
                {showsOrigin && scope === 'global' && (
                  <span className="flex shrink-0">
                    <Badge tone="accent">From a package</Badge>
                  </span>
                )}
                <ChevronRight aria-hidden className="size-4 shrink-0 text-text-muted max-md:hidden" />
              </Link>
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

interface Filter {
  q: string;
  label: string;
}

/** Kept in the address, so that Back from a profile returns to the same list. */
function useFilterInUrl(): [Filter, (filter: Filter) => void] {
  const [params, setParams] = useSearchParams();
  const q = params.get('q') ?? '';
  const label = params.get('label') ?? '';
  // The address follows a moment later, which would move the cursor in the search field.
  const [filter, setFilter] = useState<Filter>({ q, label });

  // Everything else comes from outside: the link "Personas" in the sidebar, Back and Forward.
  const isOwnChange = useNavigationType() === 'REPLACE';
  useEffect(() => {
    if (!isOwnChange) setFilter({ q, label });
  }, [isOwnChange, q, label]);

  function change(next: Filter) {
    setFilter(next);
    const filled = Object.entries(next).filter(([, value]) => value);
    setParams(filled, { replace: true });
  }
  return [filter, change];
}
