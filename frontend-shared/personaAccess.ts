import { Permission } from './permissions';
import { PersonaCharacter, PersonaMemoryFact } from './types';

// What a caller may do with a persona. This is convenience only: the backend enforces every rule.

type Has = (p: Permission) => boolean;

/** A saved persona without an explicit isReadOnly: false counts as read-only. */
export function canEditPersona(has: Has, p: PersonaCharacter): boolean {
  return has('personas:write') && (!p.id || p.isReadOnly === false);
}

export function canClonePersona(has: Has, p: PersonaCharacter): boolean {
  return has('personas:clone') && !!p.id && p.isReadOnly === true;
}

export function canDeleteFact(has: Has, userId: string, fact: PersonaMemoryFact): boolean {
  return has('memories:manage') || fact.ownerUserId === userId;
}
