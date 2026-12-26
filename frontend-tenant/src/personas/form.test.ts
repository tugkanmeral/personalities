import { describe, expect, it } from 'vitest';
import { persona } from '../testing';
import type { Persona } from './api';
import { automaticTagline, emptyForm, formOf, type FormState, isDirty, newFactor, optionsFor, toBody, validate } from './form';

const factor = { id: 'f1', category: 'Own category', key: 'own_key', label: 'Pets', value: 'Two cats', influenceDescription: '' };

/** With everything the form does not know or offer. */
const unusual = {
  ...persona('ethan', { customFactors: [{ ...factor, extra: 'kept' } as typeof factor] }),
  demographics: { ...persona('ethan').demographics, age: 130, gender: 'Not in the catalog', extra: 1 },
  socioEconomic: { ...persona('ethan').socioEconomic, profession: ' Baker ', extra: 2 },
  bigFive: { ...persona('ethan').bigFive, extra: 3 },
  valuesAndInterests: { ...persona('ethan').valuesAndInterests, speechStyleNote: 'Short sentences.', extra: 4 },
};

const inputOf = ({ id, name, avatarEmoji, summaryTagline, labels, demographics, socioEconomic, bigFive, valuesAndInterests, customFactors }: Persona) => ({
  id, name, avatarEmoji, summaryTagline, labels, demographics, socioEconomic, bigFive, valuesAndInterests, customFactors,
});

function complete(patch: Partial<FormState> = {}): FormState {
  return { ...formOf(persona('ethan')), ...patch };
}

describe('toBody', () => {
  it.each([
    ['a usual persona', persona('ethan')],
    ['unknown fields and values', unusual],
  ])('returns %s unchanged', (_name, stored) => {
    expect(toBody(formOf(stored), stored)).toEqual(inputOf(stored));
    expect(validate(formOf(stored), stored)).toEqual({});
  });

  it('trims changed texts only', () => {
    const form = formOf(unusual);
    const body = toBody({ ...form, name: ' New ', demographics: { ...form.demographics, city: ' Ankara ' } }, unusual);
    expect(body).toMatchObject({ name: 'New', demographics: { city: 'Ankara' }, socioEconomic: { profession: ' Baker ' } });
  });

  it('adds the text that is typed but not added', () => {
    const typed = { interests: ' Tea ', dislikes: 'Noise', labels: 'Çekmeköy Group' };
    expect(toBody(complete({ typed }), null)).toMatchObject({
      labels: ['cekmekoy-group'],
      valuesAndInterests: { interests: ['Bread', 'Tea'], dislikes: ['Noise'] },
    });
    expect(toBody(complete({ typed: { interests: 'BREAD', dislikes: ' ', labels: '!!' } }), null)).toMatchObject({
      labels: [],
      valuesAndInterests: { interests: ['Bread'], dislikes: [] },
    });
  });

  it('sends new details without an id and drops empty ones', () => {
    const empty = newFactor({ category: 'Custom Factor', key: 'custom_1', label: ' ', value: '', influenceDescription: '' });
    const filled = newFactor({ category: 'Home', key: 'home', label: 'Home', value: ' Flat ', influenceDescription: 'x' });
    expect(toBody(complete({ customFactors: [empty, filled] }), null).customFactors).toEqual([
      { category: 'Home', key: 'home', label: 'Home', value: 'Flat', influenceDescription: 'x' },
    ]);
  });

  it('has no id for a new persona', () => {
    expect(toBody(complete(), null)).not.toHaveProperty('id');
  });
});

describe('the short description', () => {
  const automatic = '30yo, Female • Baker (İzmir)';

  it('is empty in the form if the server wrote it, so that it is written again', () => {
    const stored = persona('ethan', { summaryTagline: automatic });
    expect(automaticTagline(stored)).toBe(automatic);
    expect(formOf(stored).summaryTagline).toBe('');
    expect(toBody(formOf(stored), stored).summaryTagline).toBe('');
  });

  it('uses the education if there is no occupation', () => {
    const { socioEconomic } = persona('ethan');
    const stored = persona('ethan', { socioEconomic: { ...socioEconomic, profession: ' ' } });
    expect(automaticTagline(stored)).toBe('30yo, Female • High School (İzmir)');
  });

  it('stays if somebody wrote it', () => {
    const stored = persona('ethan', { summaryTagline: 'My baker' });
    expect(toBody(formOf(stored), stored).summaryTagline).toBe('My baker');
  });
});

describe('validate', () => {
  const ageError = (age: string, base: Persona | null = null) => {
    const form = complete();
    return validate({ ...form, demographics: { ...form.demographics, age } }, base).age;
  };

  it('asks for everything that shapes the character', () => {
    expect(Object.keys(validate(emptyForm(), null)).sort()).toEqual(
      [
        'name', 'age', 'gender', 'city', 'country', 'maritalStatus', 'growingUpEnvironment', 'childhoodFinancialStatus',
        'educationLevel', 'currentFinancialStatus', 'financialAttitude', 'coreMotivation', 'decisionStyle',
      ].sort()
    );
  });

  it('accepts whole ages from 1 to 120, and a stored one while it is unchanged', () => {
    expect(ageError('')).toBe('Please fill this in.');
    for (const age of ['0', '3.5', '121', '-5', '1e1']) expect(ageError(age)).toMatch('whole number');
    for (const age of ['1', '120']) expect(ageError(age)).toBeUndefined();
    expect(ageError('130', unusual)).toBeUndefined();
    expect(ageError('131', unusual)).toMatch('whole number');
  });

  it('limits the name', () => {
    expect(validate(complete({ name: 'x'.repeat(100) }), null)).toEqual({});
    expect(validate(complete({ name: 'x'.repeat(101) }), null).name).toBe('At most 100 characters.');
  });

  it('refuses a half-filled detail', () => {
    const row = newFactor({ category: 'c', key: 'k', label: 'Pets', value: '', influenceDescription: '' });
    expect(validate(complete({ customFactors: [row] }), null)).toEqual({
      [`factor-${row.rowId}-value`]: 'Please fill this in.',
    });
  });

  it('accepts a stored detail without a label, but not a label that was cleared', () => {
    const stored = persona('ethan', { customFactors: [{ ...factor, label: '' }] });
    expect(validate(formOf(stored), stored)).toEqual({});

    const form = formOf(unusual);
    const [row] = form.customFactors;
    expect(validate({ ...form, customFactors: [{ ...row, label: '' }] }, unusual)).toEqual({
      [`factor-${row.rowId}-label`]: 'Please fill this in.',
    });
  });
});

describe('isDirty', () => {
  const stored = persona('ethan');
  const initial = formOf(stored);

  it('notices changes, but not those that were taken back', () => {
    const changed = { ...initial, demographics: { ...initial.demographics, age: '31' } };
    expect(isDirty(changed, initial, stored)).toBe(true);
    expect(isDirty({ ...changed, demographics: { ...changed.demographics, age: '30' } }, initial, stored)).toBe(false);
  });

  it('notices typed text that is not added', () => {
    const typed = { interests: 'Bread', dislikes: '', labels: '' };
    expect(isDirty({ ...initial, typed }, initial, stored)).toBe(true);
  });
});

it('offers a stored value that is not in the catalog', () => {
  expect(optionsFor(['a', 'b'], 'c')).toEqual(['a', 'b', 'c']);
  expect(optionsFor(['a', 'b'], 'b')).toEqual(['a', 'b']);
  expect(optionsFor(['a', 'b'], '')).toEqual(['a', 'b']);
});
