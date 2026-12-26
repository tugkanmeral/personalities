import { toKebabCase } from '@shared/text';
import type { CustomFactor, DemographicsSection } from '@shared/types';
import { withAdded } from '../ui/list';
import type { Persona, PersonaBody } from './api';
import type { FieldName } from './fields';

export interface FactorRow extends Omit<CustomFactor, 'id'> {
  /** Only stored factors have one. */
  id?: string;
  rowId: number;
}

/**
 * The input of the persona form. The sections are copies of the stored ones, so fields that the form does not
 * know stay in them.
 */
export interface FormState extends Omit<PersonaBody, 'id' | 'demographics' | 'customFactors'> {
  demographics: Omit<DemographicsSection, 'age'> & { age: string };
  customFactors: FactorRow[];
  /** Typed into a list field, but not added yet. */
  typed: { interests: string; dislikes: string; labels: string };
}

export type FormErrors = Partial<Record<FieldName | 'name' | `factor-${number}-${'label' | 'value'}`, string>>;

const MAX_NAME_LENGTH = 100;
const REQUIRED = 'Please fill this in.';
const NOTHING_TYPED = { interests: '', dislikes: '', labels: '' };

let rowCount = 0;

/** A new row for a detail of the persona. */
export function newFactor(factor: Omit<CustomFactor, 'id'>): FactorRow {
  return { ...factor, rowId: ++rowCount };
}

export function emptyForm(): FormState {
  return {
    name: '',
    avatarEmoji: '🧑',
    summaryTagline: '',
    labels: [],
    demographics: { age: '', gender: '', country: '', city: '', growingUpEnvironment: '', maritalStatus: '' },
    socioEconomic: {
      childhoodFinancialStatus: '',
      currentFinancialStatus: '',
      educationLevel: '',
      educationField: '',
      profession: '',
      financialAttitude: '',
    },
    bigFive: { openness: 50, conscientiousness: 50, extraversion: 50, agreeableness: 50, neuroticism: 50 },
    valuesAndInterests: { interests: [], dislikes: [], coreMotivation: '', decisionStyle: '', speechStyleNote: '' },
    customFactors: [],
    typed: NOTHING_TYPED,
  };
}

export function formOf(persona: Persona): FormState {
  const { name, avatarEmoji, summaryTagline, labels, demographics, socioEconomic, bigFive, valuesAndInterests } = persona;
  return {
    name,
    avatarEmoji,
    summaryTagline: summaryTagline === automaticTagline(persona) ? '' : summaryTagline,
    labels,
    demographics: { ...demographics, age: String(demographics.age) },
    socioEconomic,
    bigFive,
    valuesAndInterests,
    customFactors: persona.customFactors.map(newFactor),
    typed: NOTHING_TYPED,
  };
}

/** The description the server writes when there is none. It does not follow later changes by itself. */
export function automaticTagline({ demographics, socioEconomic }: Persona): string {
  const { age, gender, city } = demographics;
  const { profession, educationLevel } = socioEconomic;
  return `${age}yo, ${gender} • ${profession.trim() ? profession : educationLevel} (${city})`;
}

/** `base` is the stored persona, or null for a new one. */
export function toBody(form: FormState, base: Persona | null): PersonaBody {
  const { demographics, socioEconomic, valuesAndInterests, typed } = form;
  const text = (value: string, stored: string | undefined) => (value === stored ? value : value.trim());

  return {
    ...(base && { id: base.id }),
    name: text(form.name, base?.name),
    avatarEmoji: form.avatarEmoji,
    summaryTagline: text(form.summaryTagline, base?.summaryTagline),
    labels: withAdded(form.labels, toKebabCase(typed.labels)),
    demographics: {
      ...demographics,
      age: Number(demographics.age),
      city: text(demographics.city, base?.demographics.city),
      country: text(demographics.country, base?.demographics.country),
    },
    socioEconomic: { ...socioEconomic, profession: text(socioEconomic.profession, base?.socioEconomic.profession) },
    bigFive: form.bigFive,
    valuesAndInterests: {
      ...valuesAndInterests,
      interests: withAdded(valuesAndInterests.interests, typed.interests),
      dislikes: withAdded(valuesAndInterests.dislikes, typed.dislikes),
      speechStyleNote: text(valuesAndInterests.speechStyleNote, base?.valuesAndInterests.speechStyleNote),
    },
    customFactors: form.customFactors
      .filter((row) => !isEmptyRow(row))
      .map(({ rowId: _, ...factor }) => {
        const stored = base?.customFactors.find((f) => f.id === factor.id);
        return {
          ...factor,
          label: text(factor.label, stored?.label),
          value: text(factor.value, stored?.value),
          influenceDescription: text(factor.influenceDescription, stored?.influenceDescription),
        };
      }),
  };
}

function isEmptyRow({ id, label, value, influenceDescription }: FactorRow): boolean {
  return !id && !`${label}${value}${influenceDescription}`.trim();
}

export function validate(form: FormState, base: Persona | null): FormErrors {
  const { demographics, socioEconomic, valuesAndInterests } = form;
  const errors: FormErrors = {};

  const required: FormErrors = {
    name: form.name,
    age: demographics.age,
    gender: demographics.gender,
    city: demographics.city,
    country: demographics.country,
    maritalStatus: demographics.maritalStatus,
    growingUpEnvironment: demographics.growingUpEnvironment,
    childhoodFinancialStatus: socioEconomic.childhoodFinancialStatus,
    educationLevel: socioEconomic.educationLevel,
    currentFinancialStatus: socioEconomic.currentFinancialStatus,
    financialAttitude: socioEconomic.financialAttitude,
    coreMotivation: valuesAndInterests.coreMotivation,
    decisionStyle: valuesAndInterests.decisionStyle,
  };
  for (const row of form.customFactors.filter((r) => !isEmptyRow(r))) {
    const stored = base?.customFactors.find((factor) => factor.id === row.id);
    // A stored detail may lack a label, and a detail from a template has no field for it.
    if (row.label !== stored?.label) required[`factor-${row.rowId}-label`] = row.label;
    required[`factor-${row.rowId}-value`] = row.value;
  }
  for (const [field, value] of Object.entries(required)) {
    if (!value?.trim()) errors[field as keyof FormErrors] = REQUIRED;
  }

  if (form.name.trim().length > MAX_NAME_LENGTH) errors.name = `At most ${MAX_NAME_LENGTH} characters.`;
  const { age } = demographics;
  const isAge = /^\d+$/.test(age) && Number(age) >= 1 && Number(age) <= 120;
  if (age && !isAge && age !== String(base?.demographics.age)) errors.age = 'Enter a whole number from 1 to 120.';
  return errors;
}

export function isDirty(form: FormState, initial: FormState, base: Persona | null): boolean {
  const isTyped = Object.values(form.typed).some((text) => text.trim());
  return isTyped || JSON.stringify(toBody(form, base)) !== JSON.stringify(toBody(initial, base));
}

/** A stored value that the catalog does not have stays available. */
export function optionsFor(list: string[], stored: string): string[] {
  return stored && !list.includes(stored) ? [...list, stored] : list;
}
