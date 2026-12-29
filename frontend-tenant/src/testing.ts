import type { Persona } from './personas/api';

/** Lets everything that waits for an already resolved promise run. */
export const settle = () => new Promise<void>((resolve) => setTimeout(resolve));

interface Call {
  args: unknown[];
  resolve(value: unknown): Promise<void>;
  reject(error: unknown): Promise<void>;
}

/** A function whose calls are answered by hand, in any order. */
export function manual() {
  const calls: Call[] = [];
  const fn = (...args: unknown[]) =>
    new Promise<never>((resolve, reject) => {
      calls.push({
        args,
        resolve: (value) => (resolve(value as never), settle()),
        reject: (error) => (reject(error), settle()),
      });
    });
  return { fn, calls };
}

/** A package persona. */
export const persona = (id: string, patch: Partial<Persona> = {}): Persona => ({
  id,
  scope: 'global',
  isReadOnly: true,
  sourceTemplatePersonaId: null,
  name: id[0].toUpperCase() + id.slice(1),
  avatarEmoji: '🙂',
  summaryTagline: `${id} tagline`,
  labels: [],
  demographics: {
    age: 30,
    gender: 'Female',
    country: 'Türkiye',
    city: 'İzmir',
    growingUpEnvironment: 'Coastal Town',
    maritalStatus: 'Single',
  },
  socioEconomic: {
    childhoodFinancialStatus: 'Modest',
    currentFinancialStatus: 'Balanced',
    educationLevel: 'High School',
    educationField: '',
    profession: 'Baker',
    financialAttitude: 'Frugal',
  },
  bigFive: { openness: 73, conscientiousness: 50, extraversion: 50, agreeableness: 50, neuroticism: 50 },
  valuesAndInterests: {
    interests: ['Bread'],
    dislikes: [],
    coreMotivation: 'Family',
    decisionStyle: 'Intuitive',
    speechStyleNote: '',
  },
  customFactors: [],
  updatedAtUtc: '2026-01-01T00:00:00Z',
  ...patch,
});
