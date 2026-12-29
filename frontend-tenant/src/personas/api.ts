import { apiJson, apiVoid } from '@shared/client';
import { canClonePersona, canDeleteFact } from '@shared/personaAccess';
import type { Permission } from '@shared/permissions';
import type { CustomFactor, FactorCatalog, PersonaCharacter, PersonaMemoryFact } from '@shared/types';

/** What lists and pickers show. */
export type PersonaSummary = Required<Pick<PersonaCharacter, 'id' | 'name' | 'avatarEmoji' | 'summaryTagline' | 'labels'>>;

type Definition = Pick<
  PersonaCharacter,
  'demographics' | 'socioEconomic' | 'bigFive' | 'valuesAndInterests' | 'customFactors'
>;

export interface Persona
  extends PersonaSummary,
    Definition,
    Required<Pick<PersonaCharacter, 'scope' | 'isReadOnly' | 'sourceTemplatePersonaId' | 'updatedAtUtc'>> {}

export type MemoryFact = Pick<PersonaMemoryFact, 'id' | 'fact' | 'isConfidential' | 'ownerUserId' | 'createdAtUtc'>;

export interface PersonaDetail extends Persona {
  memoryFacts: MemoryFact[];
}

/** Everything the server stores. A part that is left out would be replaced by a default. */
export interface PersonaBody extends Omit<PersonaSummary, 'id'>, Omit<Definition, 'customFactors'> {
  /** Missing = a new persona. */
  id?: string;
  /** The server gives new factors their id. */
  customFactors: (Omit<CustomFactor, 'id'> & { id?: string })[];
}

export interface PersonaApi {
  list(signal?: AbortSignal): Promise<Persona[]>;
  get(id: string, signal?: AbortSignal): Promise<PersonaDetail>;
  save(body: PersonaBody): Promise<Persona>;
  copy(id: string): Promise<Persona>;
  remove(id: string): Promise<void>;
  deleteFact(personaId: string, factId: string): Promise<void>;
  catalog(signal?: AbortSignal): Promise<FactorCatalog>;
}

const PERSONAS = '/api/personas';
const pathOf = (id: string) => `${PERSONAS}/${encodeURIComponent(id)}`;

export const personaApi: PersonaApi = {
  list: (signal) => apiJson(PERSONAS, { signal }),
  get: (id, signal) => apiJson(pathOf(id), { signal }),
  save: (body) => apiJson(PERSONAS, { method: 'POST', body }),
  copy: (id) => apiJson(`${pathOf(id)}/clone`, { method: 'POST' }),
  remove: (id) => apiVoid(pathOf(id), { method: 'DELETE' }),
  deleteFact: (personaId, factId) =>
    apiVoid(`${pathOf(personaId)}/memories/${encodeURIComponent(factId)}`, { method: 'DELETE' }),
  catalog: (signal) => apiJson('/api/factors/catalog', { signal }),
};

/** Only a package persona needs a copy: others without write access could not change the copy either. */
export function canCopyPersona(has: (p: Permission) => boolean, persona: Persona): boolean {
  return persona.scope === 'global' && canClonePersona(has, persona);
}

export function canDeleteMemory(has: (p: Permission) => boolean, userId: string, fact: MemoryFact): boolean {
  return canDeleteFact(has, userId, fact as PersonaMemoryFact);
}
