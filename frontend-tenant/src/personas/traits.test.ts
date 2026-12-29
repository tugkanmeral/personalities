import { expect, it } from 'vitest';
import { TRAITS, traitText } from './traits';

it.each([
  [0, 'Very: Quiet and reserved'],
  [19, 'Very: Quiet and reserved'],
  [20, 'Rather: Quiet and reserved'],
  [39, 'Rather: Quiet and reserved'],
  [40, 'In between'],
  [59, 'In between'],
  [60, 'Rather: Outgoing and talkative'],
  [79, 'Rather: Outgoing and talkative'],
  [80, 'Very: Outgoing and talkative'],
  [100, 'Very: Outgoing and talkative'],
])('%i → %s', (score, text) => {
  expect(traitText(TRAITS[2], score)).toBe(text);
});
