import type { ReactNode } from 'react';
import type { Persona } from './api';
import { type FieldName, GROUPS, LABELS } from './fields';
import { TRAITS, traitText } from './traits';

/** The persona in plain words. */
export function PersonaDetails({ persona }: { persona: Persona }) {
  const { demographics, socioEconomic, bigFive, valuesAndInterests, customFactors } = persona;
  const values: Record<FieldName, string> = {
    ...demographics,
    ...socioEconomic,
    ...valuesAndInterests,
    age: String(demographics.age),
    interests: valuesAndInterests.interests.join(', '),
    dislikes: valuesAndInterests.dislikes.join(', '),
  };
  const facts = (...names: FieldName[]) => names.map((name) => ({ label: LABELS[name], value: values[name] }));

  return (
    <div className="space-y-8">
      <Group
        title={GROUPS.who}
        facts={facts('age', 'gender', 'city', 'country', 'maritalStatus')}
      />
      <Group
        title={GROUPS.origin}
        facts={facts('growingUpEnvironment', 'childhoodFinancialStatus', 'educationLevel', 'educationField')}
      />
      <Group title={GROUPS.work} facts={facts('profession', 'currentFinancialStatus', 'financialAttitude')} />
      <Group
        title={GROUPS.personality}
        facts={TRAITS.map((trait) => ({
          label: trait.name,
          value: traitText(trait, bigFive[trait.key]),
          extra: <TraitBar score={bigFive[trait.key]} />,
        }))}
      />
      <Group
        title={GROUPS.values}
        facts={facts('interests', 'dislikes', 'coreMotivation', 'decisionStyle', 'speechStyleNote')}
      />
      <Group title={GROUPS.more} facts={customFactors.map(({ label, value }) => ({ label, value }))} />
    </div>
  );
}

interface GroupProps {
  title: string;
  facts: { label: string; value: string; extra?: ReactNode }[];
}

function Group({ title, facts }: GroupProps) {
  const filled = facts.filter((fact) => fact.value.trim());
  if (filled.length === 0) return null;
  return (
    <section>
      <h2 className="mb-2 font-semibold">{title}</h2>
      <dl className="divide-y rounded-lg border bg-surface px-4 shadow-card">
        {filled.map(({ label, value, extra }, i) => (
          <div key={i} className="gap-4 py-3 text-sm sm:flex">
            <dt className="shrink-0 text-text-muted wrap-anywhere sm:w-52">{label}</dt>
            <dd className="min-w-0 flex-1 whitespace-pre-wrap wrap-anywhere">
              {value}
              {extra}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

function TraitBar({ score }: { score: number }) {
  return (
    <span aria-hidden className="mt-2 block h-1.5 max-w-xs rounded-full bg-surface-hover">
      <span className="relative block h-full">
        <span
          className="absolute top-1/2 size-3 -translate-1/2 rounded-full bg-accent"
          style={{ left: `${Math.min(100, Math.max(0, score))}%` }}
        />
      </span>
    </span>
  );
}
