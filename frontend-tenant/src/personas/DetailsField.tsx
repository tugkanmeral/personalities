import { useEffect, useRef, useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import type { FactorPresetTemplate } from '@shared/types';
import { Button } from '../ui/Button';
import { IconButton } from '../ui/IconButton';
import { Menu } from '../ui/Menu';
import { Select } from '../ui/Select';
import { TextArea } from '../ui/TextArea';
import { TextField } from '../ui/TextField';
import { type FactorRow, type FormErrors, newFactor } from './form';

const OWN_TEXT = 'own';

interface DetailsFieldProps {
  rows: FactorRow[];
  onChange: (rows: FactorRow[]) => void;
  templates: FactorPresetTemplate[];
  errors: FormErrors;
}

/** Whatever else describes the persona. */
export function DetailsField({ rows, onChange, templates, errors }: DetailsFieldProps) {
  const listRef = useRef<HTMLUListElement>(null);
  const addRef = useRef<HTMLDivElement>(null);
  const isAddedRef = useRef(false);
  const unused = templates.filter((template) => !rows.some((row) => row.key === template.key));

  useEffect(() => {
    if (!isAddedRef.current) return;
    isAddedRef.current = false;
    listRef.current?.lastElementChild?.querySelector<HTMLElement>('input, select')?.focus();
  }, [rows]);

  function add(factor: Omit<FactorRow, 'id' | 'rowId'>) {
    isAddedRef.current = true;
    onChange([...rows, newFactor(factor)]);
  }

  function addTemplate({ category, key, label, defaultInfluenceHint }: FactorPresetTemplate) {
    add({ category, key, label, value: '', influenceDescription: defaultInfluenceHint });
  }

  function addOwn() {
    add({ category: 'Custom Factor', key: `custom_${Date.now()}`, label: '', value: '', influenceDescription: '' });
  }

  function remove(row: FactorRow) {
    addRef.current?.querySelector('button')?.focus();
    onChange(rows.filter((other) => other !== row));
  }

  return (
    <fieldset className="min-w-0">
      <legend className="text-sm font-medium">Other details (optional)</legend>
      <p className="mt-0.5 mb-3 text-sm text-text-muted">Describe who they are, not what they should answer.</p>
      {rows.length > 0 && (
        <ul ref={listRef} className="mb-3 space-y-3">
          {rows.map((row) => (
            <DetailRow
              key={row.rowId}
              row={row}
              template={templates.find((template) => template.key === row.key)}
              onChange={(patch) => onChange(rows.map((other) => (other === row ? { ...row, ...patch } : other)))}
              onRemove={() => remove(row)}
              errors={errors}
            />
          ))}
        </ul>
      )}
      <div ref={addRef}>
        <Menu
          label="Details"
          placement="bottom-start"
          items={[
            ...unused.map((template) => ({ label: template.label, onSelect: () => addTemplate(template) })),
            { label: 'Something else', onSelect: addOwn },
          ]}
          trigger={(props) => (
            <Button {...props} icon={<Plus />}>
              Add a detail
            </Button>
          )}
        />
      </div>
    </fieldset>
  );
}

interface DetailRowProps {
  row: FactorRow;
  /** The catalog entry it was made from. */
  template?: FactorPresetTemplate;
  onChange: (patch: Partial<FactorRow>) => void;
  onRemove: () => void;
  errors: FormErrors;
}

function DetailRow({ row, template, onChange, onRemove, errors }: DetailRowProps) {
  const suggestions = template?.suggestedOptions ?? [];
  const [isOwnText, setIsOwnText] = useState(row.value !== '' && !suggestions.includes(row.value));
  const ownTextRef = useRef<HTMLInputElement>(null);
  const isChosenRef = useRef(false);
  const label = row.label || template?.label;
  const labelError = errors[`factor-${row.rowId}-label`];
  const valueError = errors[`factor-${row.rowId}-value`];

  useEffect(() => {
    if (isChosenRef.current && isOwnText) ownTextRef.current?.focus();
  }, [isOwnText]);

  function choose(value: string) {
    isChosenRef.current = true;
    setIsOwnText(value === OWN_TEXT);
    onChange({ value: value === OWN_TEXT ? '' : value });
  }

  return (
    <li className="space-y-4 rounded-lg border bg-surface p-4">
      <div className="flex items-start gap-3">
        <div className="min-w-0 flex-1 space-y-4">
          {template ? (
            <Select
              label={label!}
              value={isOwnText ? OWN_TEXT : row.value}
              onChange={(e) => choose(e.target.value)}
              options={[
                { value: '', label: 'Choose…' },
                ...suggestions.map((value) => ({ value, label: value })),
                { value: OWN_TEXT, label: 'Write my own…' },
              ]}
              error={isOwnText ? undefined : valueError}
            />
          ) : (
            <TextField
              label="What it is about"
              value={row.label}
              onChange={(e) => onChange({ label: e.target.value })}
              error={labelError}
              autoComplete="off"
            />
          )}
        </div>
        <IconButton
          label={label ? `Remove ${label}` : 'Remove this detail'}
          icon={<Trash2 />}
          iconSize="sm"
          onClick={onRemove}
          className="-mt-1.5 -mr-1.5"
        />
      </div>
      {(!template || isOwnText) && (
        <TextField
          ref={ownTextRef}
          label={template ? 'In your own words' : 'Description'}
          value={row.value}
          onChange={(e) => onChange({ value: e.target.value })}
          error={valueError}
          autoComplete="off"
        />
      )}
      <TextArea
        label="How this shapes them (optional)"
        value={row.influenceDescription}
        onChange={(e) => onChange({ influenceDescription: e.target.value })}
        rows={2}
      />
    </li>
  );
}
