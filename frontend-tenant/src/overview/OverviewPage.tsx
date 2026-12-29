import { useEffect, useState } from 'react';
import { NoPersonas } from '../personas/NoPersonas';
import { usePageTitle } from '../shell/usePageTitle';
import { RemoteContent } from '../ui/RemoteContent';
import { Select } from '../ui/Select';
import { useRemote } from '../ui/useRemote';
import { BarTable } from './BarTable';
import {
  type Activity,
  ageLine,
  ageRows,
  type Demographics,
  formatCount,
  genderRows,
  labelIsGone,
  labelOptions,
} from './overview';

export function OverviewPage() {
  usePageTitle('Overview');
  return (
    <div className="mx-auto max-w-4xl space-y-10 px-4 py-8 md:px-8">
      <h1 className="mb-6 text-xl font-semibold tracking-tight">Overview</h1>
      <ActivitySection />
      <PersonasSection />
    </div>
  );
}

function ActivitySection() {
  const activity = useRemote<Activity>('/api/dashboard/token-usage');
  return (
    <section aria-labelledby="activity">
      <h2 id="activity" className="mb-3 text-lg font-semibold">
        Activity
      </h2>
      <RemoteContent remote={activity} loadingLabel="Loading activity…">
        {({ sessionCount, messageCount, arenaSessionCount }) => (
          <>
            <dl className="grid gap-3 md:grid-cols-3 md:gap-4">
              <Tile label="Chats" count={sessionCount} />
              <Tile label="Messages" count={messageCount} />
              <Tile label="Arena questions" count={arenaSessionCount} />
            </dl>
            <p className="mt-3 text-sm text-text-muted">Everyone in your workspace. Deleted chats are not counted.</p>
          </>
        )}
      </RemoteContent>
    </section>
  );
}

function Tile({ label, count }: { label: string; count: number }) {
  return (
    <div className="rounded-lg border bg-surface px-5 py-4 shadow-card">
      <dt className="text-sm text-text-muted">{label}</dt>
      <dd className="mt-1 text-2xl font-semibold">{formatCount(count)}</dd>
    </div>
  );
}

function PersonasSection() {
  /** Empty = all personas. */
  const [label, setLabel] = useState('');
  const query = label && `?${new URLSearchParams({ label })}`;
  const demographics = useRemote<Demographics>(`/api/dashboard/demographics${query}`);
  const { data } = demographics;

  const isGone = data !== null && labelIsGone(data, label);
  useEffect(() => {
    if (isGone) setLabel('');
  }, [isGone]);

  return (
    <section aria-labelledby="personas">
      <div className="mb-3 flex flex-col gap-3 md:flex-row md:items-center md:justify-between">
        <h2 id="personas" className="text-lg font-semibold">
          Personas
        </h2>
        {data && data.availableLabels.length > 0 && (
          <div className="md:w-64">
            <Select
              label="Label"
              labelHidden
              options={labelOptions(data)}
              value={label}
              onChange={(e) => setLabel(e.target.value)}
            />
          </div>
        )}
      </div>
      <RemoteContent remote={demographics} loadingLabel="Loading personas…">
        {(shown) => (shown.totalPersonas === 0 ? <NoPersonas headingLevel={2} /> : <Charts demographics={shown} />)}
      </RemoteContent>
    </section>
  );
}

function Charts({ demographics }: { demographics: Demographics }) {
  const ages = ageRows(demographics);
  return (
    <>
      <p role="status" className="mb-3 text-sm text-text-muted">
        {ageLine(demographics)}
      </p>
      <div className="grid items-start gap-4 md:grid-cols-2">
        <div className="rounded-lg border bg-surface p-5 shadow-card">
          <BarTable
            caption="By gender"
            labelHeading="Gender"
            rows={genderRows(demographics)}
            max={demographics.filteredPersonas}
          />
        </div>
        <div className="rounded-lg border bg-surface p-5 shadow-card">
          <BarTable caption="By age" labelHeading="Age" rows={ages} max={Math.max(...ages.map((row) => row.count))} />
        </div>
      </div>
    </>
  );
}
