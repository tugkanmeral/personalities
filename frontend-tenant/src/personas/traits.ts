import type { BigFiveSection } from '@shared/types';

export interface Trait {
  key: keyof BigFiveSection;
  name: string;
  low: string;
  high: string;
}

export const TRAITS: Trait[] = [
  { key: 'openness', name: 'Curiosity', low: 'Prefers the familiar', high: 'Loves new ideas' },
  { key: 'conscientiousness', name: 'Planning', low: 'Spontaneous', high: 'Organized and careful' },
  { key: 'extraversion', name: 'Social energy', low: 'Quiet and reserved', high: 'Outgoing and talkative' },
  { key: 'agreeableness', name: 'Dealing with others', low: 'Direct and skeptical', high: 'Warm and cooperative' },
  { key: 'neuroticism', name: 'Reaction to stress', low: 'Stays calm', high: 'Worries easily' },
];

/** A score from 0 to 100 in words. */
export function traitText({ low, high }: Trait, score: number): string {
  if (score < 20) return `Very: ${low}`;
  if (score < 40) return `Rather: ${low}`;
  if (score < 60) return 'In between';
  if (score < 80) return `Rather: ${high}`;
  return `Very: ${high}`;
}
