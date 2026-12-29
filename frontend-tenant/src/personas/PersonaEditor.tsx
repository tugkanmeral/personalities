import { type FormEvent, useEffect, useRef, useState } from 'react';
import { useNavigate } from 'react-router';
import { hasErrors } from '@shared/validation';
import type { FactorCatalog } from '@shared/types';
import { usePageTitle } from '../shell/usePageTitle';
import { Banner } from '../ui/Banner';
import { Button } from '../ui/Button';
import { Dialog } from '../ui/Dialog';
import { useToast } from '../ui/Toast';
import { useIsMounted } from '../ui/useIsMounted';
import { useUnsavedGuard } from '../ui/useUnsavedGuard';
import type { Persona } from './api';
import { emptyForm, type FormErrors, formOf, type FormState, isDirty, toBody, validate } from './form';
import { PersonaForm } from './PersonaForm';
import { usePersonaSaver } from './PersonasProvider';
import type { SaveOutcome } from './savePersona';

type Problem = Exclude<SaveOutcome, { kind: 'saved' }>;

/** For somebody who has left the form. */
function reasonOf(problem: Problem): string {
  if (problem.kind === 'gone') return 'It was deleted in the meantime.';
  return problem.kind === 'changed' ? 'Someone else changed it in the meantime.' : problem.text;
}

interface PersonaEditorProps {
  /** null for a new persona. */
  stored: Persona | null;
  catalog: FactorCatalog;
  isCopy: boolean;
}

export function PersonaEditor({ stored, catalog, isCopy }: PersonaEditorProps) {
  const [base, setBase] = useState(stored);
  const [initial, setInitial] = useState(() => (stored ? formOf(stored) : emptyForm()));
  const [form, setForm] = useState(initial);
  /** What the last attempt to save complained about. */
  const [reported, setReported] = useState<FormErrors>({});
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<Problem | null>(null);

  const saver = usePersonaSaver();
  const guard = useUnsavedGuard(isDirty(form, initial, base), saving);
  const { showToast } = useToast();
  const navigate = useNavigate();
  const isMountedRef = useIsMounted();
  const formRef = useRef<HTMLFormElement>(null);
  const saveRef = useRef<HTMLButtonElement>(null);
  const problemRef = useRef<HTMLDivElement>(null);
  /** The state of the persona that this input may replace. */
  const versionRef = useRef(stored?.updatedAtUtc);

  const title = base ? `Edit ${base.name}` : 'New persona';
  usePageTitle(title);

  // An error disappears as soon as its field is right.
  const errors: FormErrors = Object.fromEntries(
    Object.entries(validate(form, base)).filter(([field]) => field in reported)
  );

  useEffect(() => {
    formRef.current!.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus();
  }, [reported]);
  useEffect(() => {
    problemRef.current?.focus();
  }, [problem]);

  async function save({ asNew = false } = {}) {
    if (saving) return;
    const found = validate(form, base);
    setReported(found);
    setProblem(null);
    if (hasErrors(found)) return;

    // The fields are disabled while saving, so they cannot keep the focus.
    saveRef.current?.focus();
    setSaving(true);
    const { id, ...input } = toBody(form, base);
    const outcome = await saver.save(asNew ? input : { id, ...input }, versionRef.current);
    setSaving(false);
    if (!outcome) return;
    if (outcome.kind !== 'saved') {
      setProblem(outcome);
      if (!isMountedRef.current) showToast({ kind: 'error', text: `Could not finish saving ${input.name}. ${reasonOf(outcome)}` });
      return;
    }
    showToast({ kind: 'success', text: `${outcome.persona.name} was saved.` });
    if (!isMountedRef.current) return;
    guard.turnOff();
    navigate(`/personas/${outcome.persona.id}`, { replace: true });
  }

  function handleSubmit(e: FormEvent) {
    e.preventDefault();
    void save();
  }

  function change(update: (form: FormState) => FormState) {
    setForm(update);
    // On a phone, the message would leave little room for the fields.
    setProblem((prev) => (prev?.kind === 'failed' ? null : prev));
  }

  function loadTheirs(current: Persona) {
    const theirs = formOf(current);
    versionRef.current = current.updatedAtUtc;
    setBase(current);
    setInitial(theirs);
    setForm(theirs);
    setReported({});
    setProblem(null);
  }

  return (
    <form ref={formRef} noValidate onSubmit={handleSubmit} className="flex h-full flex-col">
      <div className="min-h-0 flex-1 overflow-y-auto">
        <div className="mx-auto max-w-2xl px-4 pt-8 pb-10 md:px-6">
          <h1 className="mb-6 text-xl font-semibold tracking-tight wrap-anywhere">{title}</h1>
          {isCopy && (
            <div className="mb-6">
              <Banner tone="info">
                This is your own copy. It starts without memories. Give it its own name, so you can tell the two apart.
              </Banner>
            </div>
          )}
          <fieldset disabled={saving} className="min-w-0">
            <PersonaForm form={form} initial={initial} onChange={change} errors={errors} catalog={catalog} />
          </fieldset>
        </div>
      </div>

      <div className="shrink-0 border-t bg-canvas">
        <div className="mx-auto max-w-2xl space-y-3 px-4 py-3 md:px-6">
          {problem && problem.kind !== 'changed' && (
            <div ref={problemRef} tabIndex={-1} className="outline-none">
              {problem.kind === 'gone' ? (
                <Banner
                  tone="danger"
                  action={
                    <Button size="sm" onClick={() => save({ asNew: true })}>
                      Save as a new persona
                    </Button>
                  }
                >
                  This persona was deleted in the meantime.
                </Banner>
              ) : (
                <Banner tone="danger">{problem.text}</Banner>
              )}
            </div>
          )}
          <div className="flex justify-end gap-2">
            <Button onClick={() => navigate(base ? `/personas/${base.id}` : '/personas')}>
              Cancel
            </Button>
            {/* Not disabled while saving, because that would take the focus away. */}
            <Button ref={saveRef} type="submit" variant="primary" aria-busy={saving}>
              {saving ? 'Saving…' : 'Save'}
            </Button>
          </div>
        </div>
      </div>

      {problem?.kind === 'changed' && (
        <Dialog
          title="Someone else changed this persona"
          onClose={() => setProblem(null)}
          footer={
            <>
              <Button onClick={() => setProblem(null)}>Cancel</Button>
              <Button onClick={() => loadTheirs(problem.current)}>Load their version</Button>
              <Button
                variant="primary"
                onClick={() => {
                  versionRef.current = problem.current.updatedAtUtc;
                  void save();
                }}
              >
                Save mine anyway
              </Button>
            </>
          }
        >
          If you save now, their changes are lost.
        </Dialog>
      )}
      {guard.dialog}
    </form>
  );
}
