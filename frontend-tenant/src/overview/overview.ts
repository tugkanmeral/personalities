import { plural } from '@shared/text';
import type { AgeBucket, AgeSummary, DemographicsDashboard, GenderCount, TokenUsageDashboard } from '@shared/types';

export type Activity = Pick<TokenUsageDashboard, 'sessionCount' | 'messageCount' | 'arenaSessionCount'>;

export interface Demographics
  extends Pick<DemographicsDashboard, 'label' | 'totalPersonas' | 'filteredPersonas' | 'availableLabels'> {
  genders: Pick<GenderCount, 'gender' | 'count' | 'percentage'>[];
  ageBuckets: Pick<AgeBucket, 'range' | 'count'>[];
  /** null without personas. */
  ageSummary: Pick<AgeSummary, 'min' | 'max' | 'mean'> | null;
}

export interface BarRow {
  label: string;
  count: number;
  /** Already formatted. */
  share?: string;
}

export const formatCount = (count: number) => count.toLocaleString('en-US');

/** In percent of the longest possible bar. */
export function barWidth(count: number, max: number): number {
  return max > 0 ? (count / max) * 100 : 0;
}

export function percentText(percentage: number): string {
  return percentage > 0 && percentage < 1 ? '<1%' : `${Math.round(percentage)}%`;
}

export function genderRows({ genders }: Pick<Demographics, 'genders'>): BarRow[] {
  return genders.map(({ gender, count, percentage }) => ({ label: gender, count, share: percentText(percentage) }));
}

export function ageRows({ ageBuckets }: Pick<Demographics, 'ageBuckets'>): BarRow[] {
  return ageBuckets.map(({ range, count }) => ({ label: range, count }));
}

/** "3 of 12 personas, ages 7 to 58, average 33" */
export function ageLine({
  label,
  totalPersonas,
  filteredPersonas,
  ageSummary,
}: Pick<Demographics, 'label' | 'totalPersonas' | 'filteredPersonas' | 'ageSummary'>): string {
  const count = label ? `${filteredPersonas} of ${plural(totalPersonas, 'persona')}` : plural(totalPersonas, 'persona');
  if (!ageSummary) return count;
  const { min, max, mean } = ageSummary;
  if (filteredPersonas === 1) return `${count}, age ${min}`;
  if (min === max) return `${count}, all aged ${min}`;
  return `${count}, ages ${min} to ${max}, average ${Math.round(mean)}`;
}

export function labelOptions({ totalPersonas, availableLabels }: Pick<Demographics, 'totalPersonas' | 'availableLabels'>) {
  return [
    { value: '', label: `All personas (${totalPersonas})` },
    ...availableLabels.map(({ label, count }) => ({ value: label, label: `${label} (${count})` })),
  ];
}

const isSameLabel = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/** Whether the chosen label no longer exists. Only the answer for this very label can tell. */
export function labelIsGone(
  { label, availableLabels }: Pick<Demographics, 'label' | 'availableLabels'>,
  chosen: string
): boolean {
  return chosen !== '' && isSameLabel(label, chosen) && !availableLabels.some((l) => isSameLabel(l.label, chosen));
}
