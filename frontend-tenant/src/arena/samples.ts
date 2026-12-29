export interface Sample {
  question: string;
  options: string[];
}

export const SAMPLES: Sample[] = [
  { question: 'How do you usually find out what is going on in the world?', options: [] },
  {
    question: 'You unexpectedly receive $10,000 today. What do you do with it?',
    options: [
      'Put it into savings',
      'Invest it',
      'Buy something I have wanted for a long time',
      'Spend it on a trip',
    ],
  },
];
