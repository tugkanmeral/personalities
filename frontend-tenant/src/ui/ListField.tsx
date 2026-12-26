import { type KeyboardEvent, type RefObject, useRef, useState } from 'react';
import { Plus, X } from 'lucide-react';
import { Button } from './Button';
import { Field, type FieldProps } from './Field';
import { withAdded } from './list';

/** More would push the rest of the form out of sight on a phone. */
const FEW_SUGGESTIONS = 6;

interface ListFieldProps extends FieldProps {
  items: string[];
  onItemsChange: (items: string[]) => void;
  /** The text that is not added yet belongs to the parent, so that it can be saved as well. */
  typed: string;
  onTypedChange: (text: string) => void;
  /** Changes a text before it is added. */
  convert?: (text: string) => string;
  suggestions?: string[];
  /** Numbered rows instead of chips. */
  numbered?: boolean;
  disabled?: boolean;
  inputRef?: RefObject<HTMLInputElement | null>;
}

/** A list of short texts. */
export function ListField(props: ListFieldProps) {
  const { label, items, onItemsChange, typed, onTypedChange, convert, suggestions = [], numbered, disabled } = props;
  const ownInputRef = useRef<HTMLInputElement>(null);
  const inputRef = props.inputRef ?? ownInputRef;
  const [showsAll, setShowsAll] = useState(false);
  const open = suggestions.filter((text) => withAdded(items, text) !== items);

  function addTyped() {
    const text = convert ? convert(typed) : typed;
    if (text.trim()) {
      onItemsChange(withAdded(items, text));
      onTypedChange('');
    }
    inputRef.current?.focus();
  }

  function handleKeyDown(e: KeyboardEvent) {
    if (e.key !== 'Enter' || e.nativeEvent.isComposing || e.keyCode === 229) return;
    // Enter adds the text and never submits the form.
    e.preventDefault();
    addTyped();
  }

  /** The items are keyed by position: only the last button really disappears, the others show the next item. */
  function keepFocus(button: HTMLButtonElement) {
    const item = button.closest('li')!;
    if (!item.nextElementSibling) (item.previousElementSibling?.querySelector('button') ?? inputRef.current)?.focus();
  }

  const List = numbered ? 'ol' : 'ul';
  return (
    <div>
      <Field label={label} error={props.error} hint={props.hint}>
        {(control) => (
          <div className="flex gap-2">
            <input
              {...control}
              ref={inputRef}
              value={typed}
              disabled={disabled}
              autoComplete="off"
              onChange={(e) => onTypedChange(e.target.value)}
              onKeyDown={handleKeyDown}
              className={`${control.className} h-11 min-w-0`}
            />
            <Button
              icon={<Plus />}
              aria-label={`Add to ${label}`}
              disabled={disabled || !typed.trim()}
              onClick={addTyped}
              className="h-11"
            >
              Add
            </Button>
          </div>
        )}
      </Field>
      {items.length > 0 && (
        <List aria-label={label} className={numbered ? 'mt-3 space-y-2' : 'mt-3 flex flex-wrap gap-2'}>
          {items.map((item, i) => (
            <li
              key={i}
              className={`flex min-h-11 max-w-full items-center border bg-surface pl-3.5 text-sm md:min-h-9 ${
                numbered ? 'rounded-md' : 'rounded-full'
              }`}
            >
              {numbered && <span className="mr-3 text-text-muted tabular-nums">{i + 1}</span>}
              <span className="min-w-0 flex-1 py-1.5 wrap-anywhere">{item}</span>
              <button
                type="button"
                aria-label={`Remove ${item}`}
                disabled={disabled}
                onClick={(e) => {
                  keepFocus(e.currentTarget);
                  onItemsChange(items.filter((_, other) => other !== i));
                }}
                className="flex size-11 shrink-0 items-center justify-center rounded-full text-text-muted hover:text-text disabled:opacity-50 md:size-9"
              >
                <X aria-hidden className="size-4" />
              </button>
            </li>
          ))}
        </List>
      )}
      {open.length > 0 && (
        <ul aria-label={`Suggestions for ${label}`} className="mt-3 flex flex-wrap gap-2">
          {open.slice(0, showsAll ? undefined : FEW_SUGGESTIONS).map((text, i) => (
            <li key={i}>
              <button
                type="button"
                disabled={disabled}
                onClick={(e) => {
                  keepFocus(e.currentTarget);
                  onItemsChange(withAdded(items, text));
                }}
                className="flex min-h-11 items-center gap-1.5 rounded-full border border-dashed border-border-strong px-3.5 py-1 text-left text-sm text-text-muted transition-colors not-disabled:hover:bg-surface-hover not-disabled:hover:text-text disabled:opacity-50 md:min-h-9"
              >
                <Plus aria-hidden className="size-4 shrink-0" />
                {text}
              </button>
            </li>
          ))}
          {open.length > FEW_SUGGESTIONS && (
            <li>
              <Button size="sm" variant="ghost" disabled={disabled} onClick={() => setShowsAll(!showsAll)}>
                {showsAll ? 'Fewer suggestions' : 'More suggestions'}
              </Button>
            </li>
          )}
        </ul>
      )}
    </div>
  );
}
