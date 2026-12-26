import { expect, it } from 'vitest';
import { persona } from '../testing';
import { filterPersonas, labelsOf } from './filter';

const personas = [
  persona('işıl', { labels: ['study', 'cekmekoy'] }),
  persona('ethan', { labels: ['study'] }),
  persona('lily'),
];

it('lists every label once, in alphabetical order', () => {
  expect(labelsOf(personas)).toEqual(['cekmekoy', 'study']);
});

it.each([
  ['', '', ['işıl', 'ethan', 'lily']],
  ['isil', '', ['işıl']],
  ['', 'study', ['işıl', 'ethan']],
  ['ethan', 'study', ['ethan']],
  ['lily', 'study', []],
  ['', 'unknown', ['işıl', 'ethan', 'lily']],
])('search "%s" with label "%s"', (query, label, ids) => {
  expect(filterPersonas(personas, query, label).map((p) => p.id)).toEqual(ids);
});
