import type { ReactNode } from 'react';
import type { Permission } from '@shared/permissions';
import { useSession } from '../session/SessionProvider';
import { NoAccessPage } from './StatusPages';

export function RequirePermission({ permission, children }: { permission: Permission; children: ReactNode }) {
  const { hasPermission } = useSession();
  return hasPermission(permission) ? children : <NoAccessPage />;
}
