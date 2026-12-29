import { useRef } from 'react';
import { plural } from '@shared/text';
import type { PersonaSummary } from '../personas/api';
import { PersonaPicker } from '../personas/PersonaPicker';
import { SelectedPersonas } from '../personas/SelectedPersonas';
import { Button } from '../ui/Button';
import { ListField } from '../ui/ListField';
import { TextArea } from '../ui/TextArea';
import { useArena } from './ArenaProvider';
import { SAMPLES } from './samples';

interface ArenaFormProps {
  personas: PersonaSummary[];
  onAsk: () => boolean;
}

export function ArenaForm({ personas, onAsk }: ArenaFormProps) {
  const { state, store } = useArena();
  const { selectedIds, question, options, typedOption, run, error } = state;
  const questionRef = useRef<HTMLTextAreaElement>(null);
  const optionRef = useRef<HTMLInputElement>(null);
  const searchRef = useRef<HTMLInputElement>(null);
  const selected = selectedIds.flatMap((id) => personas.find((p) => p.id === id) ?? []);
  const errorAt = (field: string) => (error?.field === field ? error.text : undefined);

  function ask() {
    if (onAsk()) return;
    const field = store.getSnapshot().error?.field;
    if (field === 'question') questionRef.current?.focus();
    if (field === 'options') optionRef.current?.focus();
  }

  return (
    <div className="space-y-8">
      <div>
        <TextArea
          ref={questionRef}
          label="Question"
          value={question}
          onChange={(e) => store.edit({ question: e.target.value })}
          error={errorAt('question')}
        />
        {!question && options.length === 0 && !typedOption && (
          <div className="mt-3 text-sm">
            <p className="text-text-muted">Or start with an example:</p>
            <ul className="mt-2 space-y-2">
              {SAMPLES.map((sample) => (
                <li key={sample.question}>
                  <button
                    type="button"
                    onClick={() => {
                      store.edit(sample);
                      questionRef.current?.focus();
                    }}
                    className="min-h-11 rounded-md border bg-surface px-3.5 py-2 text-left transition-colors hover:bg-surface-hover"
                  >
                    {sample.question}
                  </button>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>

      <ListField
        label="Options to rank (optional)"
        hint="Each persona puts them in order of preference."
        error={errorAt('options')}
        items={options}
        onItemsChange={(items) => store.edit({ options: items })}
        typed={typedOption}
        onTypedChange={(text) => store.edit({ typedOption: text })}
        inputRef={optionRef}
        numbered
      />

      <section aria-labelledby="arena-personas">
        <h2 id="arena-personas" className="mb-1.5 text-sm font-medium">
          Who do you want to ask?
        </h2>
        <PersonaPicker
          personas={personas}
          selectedIds={selectedIds}
          onChange={(ids) => store.edit({ selectedIds: ids })}
          searchRef={searchRef}
          groupTools
        />
      </section>

      <div className="space-y-3">
        <SelectedPersonas
          personas={selected}
          onRemove={(id) => store.edit({ selectedIds: selectedIds.filter((other) => other !== id) })}
          fallbackRef={searchRef}
        />
        {errorAt('personas') && (
          <p role="alert" className="text-sm text-danger">
            {errorAt('personas')}
          </p>
        )}
        <Button variant="primary" loading={!!run} onClick={ask} className="max-md:w-full">
          {run ? 'Asking…' : selected.length > 0 ? `Ask ${plural(selected.length, 'persona')}` : 'Ask'}
        </Button>
      </div>
    </div>
  );
}
