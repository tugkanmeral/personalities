import { useId } from 'react';

const EMOJIS = [
  { emoji: '🧑', name: 'Person' },
  { emoji: '🧒', name: 'Child' },
  { emoji: '👵', name: 'Older woman' },
  { emoji: '👩‍💻', name: 'Woman at a computer' },
  { emoji: '👨‍🔬', name: 'Man in a laboratory' },
  { emoji: '🏍️', name: 'Motorcycle' },
  { emoji: '🎀', name: 'Ribbon' },
  { emoji: '📰', name: 'Newspaper' },
  { emoji: '🎨', name: 'Paint palette' },
  { emoji: '🚀', name: 'Rocket' },
  { emoji: '🎸', name: 'Guitar' },
  { emoji: '📚', name: 'Books' },
  { emoji: '💼', name: 'Briefcase' },
];

interface EmojiFieldProps {
  value: string;
  /** Offered as well if it is not in the list. */
  stored: string;
  onChange: (emoji: string) => void;
}

export function EmojiField({ value, stored, onChange }: EmojiFieldProps) {
  const groupName = useId();
  const isKnown = EMOJIS.some(({ emoji }) => emoji === stored);
  const choices = isKnown ? EMOJIS : [{ emoji: stored, name: 'Current picture' }, ...EMOJIS];
  return (
    <fieldset className="min-w-0">
      <legend className="mb-1.5 text-sm font-medium">Picture</legend>
      <div className="flex flex-wrap gap-1.5">
        {choices.map(({ emoji, name }) => (
          <label
            key={emoji}
            title={name}
            className="relative flex size-11 cursor-pointer items-center justify-center rounded-md border bg-surface text-xl transition-colors hover:bg-surface-hover has-checked:border-accent has-checked:bg-accent-soft has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-focus has-disabled:cursor-not-allowed has-disabled:opacity-50"
          >
            <input
              type="radio"
              name={groupName}
              aria-label={name}
              checked={value === emoji}
              onChange={() => onChange(emoji)}
              className="absolute inset-0 cursor-pointer opacity-0"
            />
            <span aria-hidden>{emoji}</span>
          </label>
        ))}
      </div>
    </fieldset>
  );
}
