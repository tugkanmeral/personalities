import type { Permission } from '@shared/permissions';

/** In landing order: the first page a user may open is where they start. */
export const PAGES = [
  { path: '/chat', label: 'New chat', permission: 'chat:use' },
  { path: '/arena', label: 'Arena', permission: 'arena:use' },
  { path: '/personas', label: 'Personas', permission: 'personas:read' },
  { path: '/overview', label: 'Overview', permission: 'dashboard:read' },
  { path: '/settings/packages', label: 'Packages', permission: 'packages:toggle' },
  { path: '/settings/team', label: 'Team', permission: 'users:manage' },
] as const satisfies readonly { path: string; label: string; permission: Permission }[];

type Page = (typeof PAGES)[number];
export type PagePath = Page['path'];

type Has = (p: Permission) => boolean;

// This is convenience only: the backend enforces every permission.
export function allowedPages(has: Has): Page[] {
  return PAGES.filter((page) => has(page.permission));
}

/** null when the user may open no page at all. */
export function landingPath(has: Has): PagePath | null {
  return allowedPages(has)[0]?.path ?? null;
}
