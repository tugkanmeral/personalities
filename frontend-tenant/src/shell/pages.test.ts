import { describe, expect, it } from 'vitest';
import type { Permission } from '@shared/permissions';
import { allowedPages, landingPath } from './pages';

const USER: Permission[] = ['personas:read', 'chat:use', 'arena:use'];
const MANAGER: Permission[] = [
  ...USER,
  'packages:toggle',
  'users:manage',
  'personas:write',
  'personas:clone',
  'dashboard:read',
  'memories:manage',
];

const has = (permissions: Permission[]) => (p: Permission) => permissions.includes(p);

describe('pages', () => {
  it.each<[string, Permission[], string[]]>([
    ['manager', MANAGER, ['/chat', '/arena', '/personas', '/overview', '/settings/packages', '/settings/team']],
    ['user', USER, ['/chat', '/arena', '/personas']],
    ['only arena:use', ['arena:use'], ['/arena']],
    ['user without chat:use', USER.filter((p) => p !== 'chat:use'), ['/arena', '/personas']],
    ['no permission', [], []],
  ])('%s', (_name, permissions, paths) => {
    expect(allowedPages(has(permissions)).map((page) => page.path)).toEqual(paths);
    expect(landingPath(has(permissions))).toBe(paths[0] ?? null);
  });
});
