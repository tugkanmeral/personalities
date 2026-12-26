import type { ReactNode } from 'react';
import { toKebabCase } from '@shared/text';
import type { DemographicsSection, FactorCatalog, SocioEconomicSection, ValuesAndInterestsSection } from '@shared/types';
import { ListField } from '../ui/ListField';
import { Select } from '../ui/Select';
import { TextArea } from '../ui/TextArea';
import { TextField } from '../ui/TextField';
import { DetailsField } from './DetailsField';
import { EmojiField } from './EmojiField';
import { type FieldName, GROUPS, LABELS } from './fields';
import { type FormErrors, type FormState, optionsFor } from './form';
import { TraitSlider } from './TraitSlider';
import { TRAITS } from './traits';

const ADULT_AGE = 18;

interface PersonaFormProps {
  form: FormState;
  /** The input at the start. */
  initial: FormState;
  /** Takes a function, because one action can change two fields. */
  onChange: (change: (form: FormState) => FormState) => void;
  errors: FormErrors;
  catalog: FactorCatalog;
}

export function PersonaForm({ form, initial, onChange, errors, catalog }: PersonaFormProps) {
  const { demographics, socioEconomic, valuesAndInterests, typed } = form;
  const set = (patch: Partial<FormState>) => onChange((prev) => ({ ...prev, ...patch }));
  const setDemographics = (patch: Partial<FormState['demographics']>) =>
    onChange((prev) => ({ ...prev, demographics: { ...prev.demographics, ...patch } }));
  const setSocioEconomic = (patch: Partial<SocioEconomicSection>) =>
    onChange((prev) => ({ ...prev, socioEconomic: { ...prev.socioEconomic, ...patch } }));
  const setValues = (patch: Partial<ValuesAndInterestsSection>) =>
    onChange((prev) => ({ ...prev, valuesAndInterests: { ...prev.valuesAndInterests, ...patch } }));
  const setTyped = (patch: Partial<FormState['typed']>) =>
    onChange((prev) => ({ ...prev, typed: { ...prev.typed, ...patch } }));

  /** What the fields with a fixed list of answers have in common. */
  const choice = (name: FieldName, list: string[], stored: string, emptyLabel = 'Choose…') => ({
    label: LABELS[name],
    error: errors[name],
    options: [
      { value: '', label: emptyLabel },
      ...optionsFor(list, stored).map((value) => ({ value, label: value })),
    ],
  });
  const demographic = (name: keyof DemographicsSection, list: string[]) => (
    <Select
      {...choice(name, list, initial.demographics[name])}
      value={demographics[name]}
      onChange={(e) => setDemographics({ [name]: e.target.value })}
    />
  );
  const socioEconomicChoice = (name: keyof SocioEconomicSection, list: string[]) => (
    <Select
      {...choice(name, list, initial.socioEconomic[name])}
      value={socioEconomic[name]}
      onChange={(e) => setSocioEconomic({ [name]: e.target.value })}
    />
  );
  const value = (name: 'coreMotivation' | 'decisionStyle', list: string[]) => (
    <Select
      {...choice(name, list, initial.valuesAndInterests[name])}
      value={valuesAndInterests[name]}
      onChange={(e) => setValues({ [name]: e.target.value })}
    />
  );

  return (
    <div className="space-y-10">
      <Group title={GROUPS.who}>
        <TextField
          label="Name"
          value={form.name}
          onChange={(e) => set({ name: e.target.value })}
          error={errors.name}
          autoComplete="off"
        />
        <EmojiField value={form.avatarEmoji} stored={initial.avatarEmoji} onChange={(avatarEmoji) => set({ avatarEmoji })} />
        <Pair>
          <TextField
            label={LABELS.age}
            // Not type="number": there the mouse wheel changes the value.
            inputMode="numeric"
            value={demographics.age}
            onChange={(e) => setDemographics({ age: e.target.value.trim() })}
            error={errors.age}
            hint={
              demographics.age && Number(demographics.age) < ADULT_AGE
                ? 'For a child, also check family status, finances today and attitude to money.'
                : undefined
            }
            autoComplete="off"
          />
          {demographic('gender', catalog.genders)}
        </Pair>
        <Pair>
          <TextField
            label={LABELS.city}
            value={demographics.city}
            onChange={(e) => setDemographics({ city: e.target.value })}
            error={errors.city}
            autoComplete="off"
          />
          <TextField
            label={LABELS.country}
            value={demographics.country}
            onChange={(e) => setDemographics({ country: e.target.value })}
            error={errors.country}
            autoComplete="off"
          />
        </Pair>
        {demographic('maritalStatus', catalog.maritalStatuses)}
      </Group>

      <Group title={GROUPS.origin}>
        {demographic('growingUpEnvironment', catalog.growingUpEnvironments)}
        {socioEconomicChoice('childhoodFinancialStatus', catalog.childhoodFinancialStatuses)}
        {socioEconomicChoice('educationLevel', catalog.educationLevels)}
        <Select
          {...choice('educationField', catalog.educationFields, initial.socioEconomic.educationField, 'Not specified')}
          label={`${LABELS.educationField} (optional)`}
          value={socioEconomic.educationField}
          onChange={(e) => setSocioEconomic({ educationField: e.target.value })}
        />
      </Group>

      <Group title={GROUPS.work}>
        <TextField
          label={`${LABELS.profession} (optional)`}
          value={socioEconomic.profession}
          onChange={(e) => setSocioEconomic({ profession: e.target.value })}
          autoComplete="off"
        />
        {socioEconomicChoice('currentFinancialStatus', catalog.currentFinancialStatuses)}
        {socioEconomicChoice('financialAttitude', catalog.financialAttitudes)}
      </Group>

      <Group title={GROUPS.personality}>
        {TRAITS.map((trait) => (
          <TraitSlider
            key={trait.key}
            trait={trait}
            score={form.bigFive[trait.key]}
            onChange={(score) => set({ bigFive: { ...form.bigFive, [trait.key]: score } })}
          />
        ))}
      </Group>

      <Group title={GROUPS.values}>
        <ListField
          label={`${LABELS.interests} (optional)`}
          items={valuesAndInterests.interests}
          onItemsChange={(interests) => setValues({ interests })}
          typed={typed.interests}
          onTypedChange={(interests) => setTyped({ interests })}
          suggestions={catalog.suggestedInterests}
        />
        <ListField
          label={`${LABELS.dislikes} (optional)`}
          items={valuesAndInterests.dislikes}
          onItemsChange={(dislikes) => setValues({ dislikes })}
          typed={typed.dislikes}
          onTypedChange={(dislikes) => setTyped({ dislikes })}
        />
        {value('coreMotivation', catalog.coreMotivations)}
        {value('decisionStyle', catalog.decisionStyles)}
        <TextArea
          label={`${LABELS.speechStyleNote} (optional)`}
          value={valuesAndInterests.speechStyleNote}
          onChange={(e) => setValues({ speechStyleNote: e.target.value })}
        />
      </Group>

      <Group title={GROUPS.more}>
        <DetailsField
          rows={form.customFactors}
          onChange={(customFactors) => set({ customFactors })}
          templates={catalog.extensibleFactorTemplates}
          errors={errors}
        />
        <TextField
          label="Short description (optional)"
          hint="Shown in lists, and to other personas in group chats. Leave empty to create it from the details above."
          value={form.summaryTagline}
          onChange={(e) => set({ summaryTagline: e.target.value })}
          autoComplete="off"
        />
        <ListField
          label="Labels (optional)"
          hint="Group personas that belong together, for example cekmekoy-study."
          items={form.labels}
          onItemsChange={(labels) => set({ labels })}
          typed={typed.labels}
          onTypedChange={(labels) => setTyped({ labels })}
          convert={toKebabCase}
        />
      </Group>
    </div>
  );
}

function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <fieldset className="min-w-0">
      <legend className="mb-4 text-lg font-semibold">{title}</legend>
      <div className="space-y-5">{children}</div>
    </fieldset>
  );
}

function Pair({ children }: { children: ReactNode }) {
  return <div className="grid items-start gap-5 sm:grid-cols-2 sm:gap-4">{children}</div>;
}
