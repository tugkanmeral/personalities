import { ApiError, errorText, isAbortError, isOutcomeUnknown } from '@shared/client';
import type { Persona, PersonaApi, PersonaBody, PersonaDetail } from './api';
import type { PersonaStore } from './personaStore';

export type SaveOutcome =
  | { kind: 'saved'; persona: Persona }
  /** Somebody else saved this persona since it was loaded. */
  | { kind: 'changed'; current: PersonaDetail }
  /** The persona was deleted. */
  | { kind: 'gone' }
  | { kind: 'failed'; text: string };

type Answer<T> = { value: T; error?: undefined } | { value?: undefined; error: unknown };

export type PersonaSaver = ReturnType<typeof createPersonaSaver>;

const LOOK_TIMEOUT_MS = 15_000;

const LIMIT_REACHED =
  'Your workspace has reached its limit of custom personas. Delete one you no longer need, or ask your PersonaLab contact for a higher limit.';
const READ_ONLY = 'You can no longer change this persona. Your changes were not saved.';
const NOT_STORED = 'The server did not answer and your changes were not saved. Please try again.';
const MAYBE_STORED = 'The server did not answer. The persona may still have been saved.';
const LOOK_FAILED = 'The server did not answer. Your changes may have been saved or not.';

const failed = (text: string): SaveOutcome => ({ kind: 'failed', text });
const hasCode = (err: unknown, code: string) => err instanceof ApiError && err.code === code;
const isNotFound = (err: unknown) => err instanceof ApiError && err.status === 404;

/** The server writes the same time with more or fewer digits. */
const isSameVersion = (a: string, b: string) => Date.parse(a) === Date.parse(b);

/** JSON that does not depend on the order of the fields. */
function canonical(value: unknown): string {
  return JSON.stringify(value, (_key, part) =>
    part && typeof part === 'object' && !Array.isArray(part)
      ? Object.fromEntries(Object.entries(part).sort(([a], [b]) => (a < b ? -1 : 1)))
      : part
  );
}

/** Ignores what the server changes while saving: tagline, labels and the ids of the details. */
function hasSameInput(a: PersonaBody, b: PersonaBody): boolean {
  const inputOf = ({ name, avatarEmoji, demographics, socioEconomic, bigFive, valuesAndInterests, ...rest }: PersonaBody) =>
    canonical([
      [name, avatarEmoji, demographics, socioEconomic, bigFive, valuesAndInterests],
      rest.customFactors.map(({ id: _, ...factor }) => factor),
    ]);
  return inputOf(a) === inputOf(b);
}

/** Throws only if the session has ended. */
async function answerOf<T>(request: Promise<T>): Promise<Answer<T>> {
  try {
    return { value: await request };
  } catch (error) {
    if (isAbortError(error)) throw error;
    return { error };
  }
}

/**
 * Saves and copies for one page. If an answer gets lost, it looks once whether the server stored the persona.
 * It never sends anything again by itself.
 */
export function createPersonaSaver({ api, store }: { api: PersonaApi; store: PersonaStore }) {
  let running = false;
  /** Sent with an unknown outcome. The next attempt looks for it first. */
  let unsureUpdate: PersonaBody | null = null;
  let unsureAddition: { body?: PersonaBody; isStored(p: Persona): boolean } | null = null;
  /** Turned out to be stored after all, while the input has changed: later saves update it. */
  let adopted: Persona | null = null;

  function saved(persona: Persona): SaveOutcome {
    unsureUpdate = unsureAddition = null;
    store.put(persona);
    return { kind: 'saved', persona };
  }

  function gone(id: string): SaveOutcome {
    adopted = null;
    store.remove(id);
    return { kind: 'gone' };
  }

  function refused(error: unknown, prefix = 'Your changes were not saved.'): SaveOutcome {
    if (hasCode(error, 'persona_limit_reached')) return failed(LIMIT_REACHED);
    if (hasCode(error, 'persona_read_only')) return failed(READ_ONLY);
    return failed(`${prefix} ${errorText(error)}`);
  }

  // ================= UPDATE =================

  async function update(id: string, body: PersonaBody, version: string): Promise<SaveOutcome> {
    const refusedOrGone = (error: unknown) => (isNotFound(error) ? gone(id) : refused(error));

    const { value: current, error } = await answerOf(api.get(id));
    if (!current) return refusedOrGone(error);
    if (!isSameVersion(current.updatedAtUtc, version)) {
      if (!unsureUpdate || !hasSameInput(current, unsureUpdate)) return { kind: 'changed', current };
      if (canonical(unsureUpdate) === canonical(body)) return saved(current);
    }

    const answer = await answerOf(api.save(body));
    if (answer.value) return saved(answer.value);
    if (!isOutcomeUnknown(answer.error)) return refusedOrGone(answer.error);

    unsureUpdate = body;
    const look = await answerOf(api.get(id, AbortSignal.timeout(LOOK_TIMEOUT_MS)));
    if (!look.value) return isNotFound(look.error) ? gone(id) : failed(LOOK_FAILED);
    if (isSameVersion(look.value.updatedAtUtc, current.updatedAtUtc)) return failed(NOT_STORED);
    return hasSameInput(look.value, body) ? saved(look.value) : { kind: 'changed', current: look.value };
  }

  // ================= CREATE AND COPY =================

  function lookForAddition(): Promise<Answer<Persona | undefined>> {
    const { isStored } = unsureAddition!;
    return answerOf(api.list(AbortSignal.timeout(LOOK_TIMEOUT_MS)).then((list) => list.find(isStored)));
  }

  /** `isResult` recognizes the new persona if the answer gets lost. */
  async function add(
    send: () => Promise<Persona>,
    isResult: (p: Persona) => boolean,
    onRefused: (error: unknown) => SaveOutcome,
    body?: PersonaBody
  ): Promise<SaveOutcome> {
    const { status, items } = store.getSnapshot();
    const before = status === 'ready' ? { value: items } : await answerOf(api.list());
    if (!before.value) return refused(before.error);
    const known = new Set(before.value.map((p) => p.id));

    const answer = await answerOf(send());
    if (answer.value) return saved(answer.value);
    if (!isOutcomeUnknown(answer.error)) return onRefused(answer.error);

    unsureAddition = { body, isStored: (p) => p.scope === 'tenant' && !known.has(p.id) && isResult(p) };
    const look = await lookForAddition();
    if (look.error) return failed(LOOK_FAILED);
    return look.value ? saved(look.value) : failed(MAYBE_STORED);
  }

  async function create(body: PersonaBody): Promise<SaveOutcome> {
    if (unsureAddition) {
      const look = await lookForAddition();
      if (look.error) return failed(LOOK_FAILED);
      if (look.value && canonical(unsureAddition.body) === canonical(body)) return saved(look.value);
      adopted = look.value ?? null;
      unsureAddition = null;
    }
    if (adopted) return update(adopted.id, { ...body, id: adopted.id }, adopted.updatedAtUtc);
    return add(() => api.save(body), (p) => hasSameInput(p, body), refused, body);
  }

  async function copy(id: string): Promise<SaveOutcome> {
    if (unsureAddition) {
      const look = await lookForAddition();
      if (look.error) return failed(LOOK_FAILED);
      if (look.value) return saved(look.value);
    }
    return add(
      () => api.copy(id),
      (p) => p.sourceTemplatePersonaId === id,
      (error) => (isNotFound(error) ? gone(id) : refused(error, 'Could not copy this persona.'))
    );
  }

  /** null: ignored, because a save is running or the session has ended. */
  async function run(work: () => Promise<SaveOutcome>): Promise<SaveOutcome | null> {
    if (running) return null;
    running = true;
    try {
      return await work();
    } catch (error) {
      if (isAbortError(error)) return null;
      throw error;
    } finally {
      running = false;
    }
  }

  return {
    /** `version` is the `updatedAtUtc` that the input of an existing persona is based on. */
    save: (body: PersonaBody, version?: string) =>
      run(() => (body.id && version ? update(body.id, body, version) : create(body))),
    copy: (id: string) => run(() => copy(id)),
  };
}
