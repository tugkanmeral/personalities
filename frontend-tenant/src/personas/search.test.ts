import { expect, it } from 'vitest';
import { matchesSearch } from './search';

const persona = {
  id: 'p',
  name: 'İpek Işık',
  avatarEmoji: '🙂',
  summaryTagline: 'Retired teacher',
  labels: ['turkey-istanbul-çekmeköy'],
};

it.each([
  ['', true],
  ['ipek', true],
  ['IŞIK', true],
  ['isik', true],
  ['TEACHER', true],
  ['cekmekoy', true],
  ['Çekmeköy  teacher ', true],
  ['ipek doctor', false],
])('"%s" → %s', (query, expected) => {
  expect(matchesSearch(persona, query)).toBe(expected);
});
