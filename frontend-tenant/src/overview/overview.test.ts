import { describe, expect, it } from 'vitest';
import { ageLine, ageRows, barWidth, formatCount, genderRows, labelIsGone, labelOptions, percentText } from './overview';

describe('rows', () => {
  it('keeps the order of the server and empty age ranges', () => {
    const ageBuckets = [
      { range: '0-12', count: 0 },
      { range: '13-17', count: 5 },
      { range: '18-24', count: 1 },
    ];
    expect(ageRows({ ageBuckets })).toEqual([
      { label: '0-12', count: 0 },
      { label: '13-17', count: 5 },
      { label: '18-24', count: 1 },
    ]);
  });

  it('gives genders their share', () => {
    const genders = [
      { gender: 'Male', count: 2, percentage: 66.7 },
      { gender: 'Female', count: 1, percentage: 33.3 },
    ];
    expect(genderRows({ genders })).toEqual([
      { label: 'Male', count: 2, share: '67%' },
      { label: 'Female', count: 1, share: '33%' },
    ]);
  });

  it('works with one persona and with none', () => {
    expect(genderRows({ genders: [{ gender: 'Male', count: 1, percentage: 100 }] })).toEqual([
      { label: 'Male', count: 1, share: '100%' },
    ]);
    expect(genderRows({ genders: [] })).toEqual([]);
  });
});

it.each([
  [0, 4, 0],
  [1, 1000, 0.1],
  [1, 4, 25],
  [4, 4, 100],
  [0, 0, 0],
])('barWidth of %d with a maximum of %d is %d', (count, max, width) => {
  expect(barWidth(count, max)).toBeCloseTo(width);
});

it.each([
  [0, '0%'],
  [0.4, '<1%'],
  [33.3, '33%'],
  [66.7, '67%'],
  [100, '100%'],
])('percentText of %d is %s', (percentage, text) => {
  expect(percentText(percentage)).toBe(text);
});

it('separates thousands', () => {
  expect(formatCount(1284)).toBe('1,284');
});

describe('ageLine', () => {
  const all = { label: '', totalPersonas: 12, filteredPersonas: 12 };
  const ages = (min: number, max: number, mean: number) => ({ ageSummary: { min, max, mean } });

  it.each([
    ['several', { ...all, ...ages(7, 58, 33.3) }, '12 personas, ages 7 to 58, average 33'],
    ['one', { label: '', totalPersonas: 1, filteredPersonas: 1, ...ages(35, 35, 35) }, '1 persona, age 35'],
    ['equal ages', { ...all, ...ages(35, 35, 35) }, '12 personas, all aged 35'],
    ['filtered', { ...all, label: 'x', filteredPersonas: 3, ...ages(20, 41, 30.5) }, '3 of 12 personas, ages 20 to 41, average 31'],
    ['filtered to one', { ...all, label: 'x', filteredPersonas: 1, ...ages(20, 20, 20) }, '1 of 12 personas, age 20'],
    ['no summary', { ...all, label: 'x', filteredPersonas: 0, ageSummary: null }, '0 of 12 personas'],
  ])('%s', (_name, data, line) => {
    expect(ageLine(data)).toBe(line);
  });
});

it('offers all personas first, then the labels in their order', () => {
  const availableLabels = [
    { label: 'starter-pack', count: 3 },
    { label: 'berlin', count: 1 },
  ];
  expect(labelOptions({ totalPersonas: 4, availableLabels })).toEqual([
    { value: '', label: 'All personas (4)' },
    { value: 'starter-pack', label: 'starter-pack (3)' },
    { value: 'berlin', label: 'berlin (1)' },
  ]);
});

describe('labelIsGone', () => {
  const availableLabels = [{ label: 'berlin', count: 1 }];
  it.each([
    ['is still there, written differently', { label: 'berlin', availableLabels }, 'Berlin', false],
    ['is missing', { label: 'Paris', availableLabels }, 'paris', true],
    ['is not what the answer is about', { label: 'berlin', availableLabels }, 'paris', false],
    ['is "All personas"', { label: '', availableLabels: [] }, '', false],
  ])('the label %s', (_name, data, chosen, gone) => {
    expect(labelIsGone(data, chosen)).toBe(gone);
  });
});
