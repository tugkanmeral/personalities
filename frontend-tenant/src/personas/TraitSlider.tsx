import { useId } from 'react';
import { type Trait, traitText } from './traits';

interface TraitSliderProps {
  trait: Trait;
  score: number;
  onChange: (score: number) => void;
}

export function TraitSlider({ trait, score, onChange }: TraitSliderProps) {
  const id = useId();
  const text = traitText(trait, score);
  return (
    <div>
      <div className="flex flex-wrap items-baseline justify-between gap-x-4">
        <label htmlFor={id} className="text-sm font-medium">
          {trait.name}
        </label>
        <span aria-hidden className="text-sm text-text-muted">
          {text}
        </span>
      </div>
      <input
        id={id}
        type="range"
        min={0}
        max={100}
        value={score}
        aria-valuetext={text}
        onChange={(e) => onChange(Number(e.target.value))}
        className="block h-11 w-full cursor-pointer accent-accent disabled:cursor-not-allowed disabled:opacity-50 md:h-9"
      />
      <div aria-hidden className="flex justify-between gap-4 text-xs text-text-muted">
        <span>{trait.low}</span>
        <span className="text-right">{trait.high}</span>
      </div>
    </div>
  );
}
