import type { PersonaSummary } from './api';

/** Lower case without accents: "Çekmeköy" becomes "cekmekoy". */
function plain(text: string): string {
  return text
    .toLowerCase()
    .replace(/ı/g, 'i')
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '');
}

/** True if every word of the query occurs in the name, tagline or labels. */
export function matchesSearch(persona: PersonaSummary, query: string): boolean {
  const text = plain([persona.name, persona.summaryTagline, ...(persona.labels ?? [])].join(' '));
  return plain(query)
    .split(/\s+/)
    .every((word) => text.includes(word));
}
