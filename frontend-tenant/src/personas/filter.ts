import type { PersonaSummary } from './api';
import { matchesSearch } from './search';

/** All labels in use, in alphabetical order. */
export function labelsOf(personas: PersonaSummary[]): string[] {
  return [...new Set(personas.flatMap((p) => p.labels))].sort((a, b) => a.localeCompare(b));
}

/** An empty label, or one that no persona has, stands for all labels. */
export function filterPersonas<T extends PersonaSummary>(personas: T[], query: string, label: string): T[] {
  const isKnown = personas.some((p) => p.labels.includes(label));
  return personas.filter((p) => (!isKnown || p.labels.includes(label)) && matchesSearch(p, query));
}
