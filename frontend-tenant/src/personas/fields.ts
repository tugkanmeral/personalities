/** Texts that the form and the profile share. */
export const GROUPS = {
  who: 'Who they are',
  origin: 'Where they come from',
  work: 'Work and money',
  personality: 'Personality',
  values: 'What matters to them',
  more: 'More',
};

export const LABELS = {
  age: 'Age',
  gender: 'Gender',
  city: 'City',
  country: 'Country',
  maritalStatus: 'Family status',
  growingUpEnvironment: 'Grew up in',
  childhoodFinancialStatus: 'Family finances in childhood',
  educationLevel: 'Education',
  educationField: 'Field of study',
  profession: 'Occupation',
  currentFinancialStatus: 'Finances today',
  financialAttitude: 'Attitude to money',
  interests: 'Interests',
  dislikes: 'Dislikes',
  coreMotivation: 'What drives them',
  decisionStyle: 'How they decide',
  speechStyleNote: 'How they talk',
};

export type FieldName = keyof typeof LABELS;
