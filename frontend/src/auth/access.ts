import { PersonaCharacter, PersonaMemoryFact } from '../types';
import { Permission } from './permissions';

// Which parts of the UI a caller sees. This is convenience only: the backend enforces every rule.

export type TabId = 'dashboard' | 'arena' | 'chat' | 'studio' | 'tenant-admin' | 'platform-admin';

type Has = (p: Permission) => boolean;

/** In header order. */
export function visibleTabs(has: Has, isPlatformContext: boolean): TabId[] {
  const tabs: TabId[] = [];
  if (has('dashboard:read')) tabs.push('dashboard');
  if (has('arena:use')) tabs.push('arena');
  if (has('chat:use')) tabs.push('chat');
  if (has('personas:write')) tabs.push('studio');
  // These endpoints act on the effective tenant, and the system tenant has no customer team or packages.
  if (!isPlatformContext && (has('packages:toggle') || has('users:manage'))) tabs.push('tenant-admin');
  if (has('tenants:manage') || has('packages:publish')) tabs.push('platform-admin');
  return tabs;
}

const LANDING_ORDER: TabId[] = ['dashboard', 'chat', 'arena', 'studio', 'tenant-admin', 'platform-admin'];

export function defaultTab(tabs: TabId[]): TabId | null {
  return LANDING_ORDER.find((tab) => tabs.includes(tab)) ?? null;
}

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
