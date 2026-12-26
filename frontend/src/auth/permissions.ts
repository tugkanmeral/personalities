/** Always check permissions, never the role: the role is display text only. */
export type Permission =
  | 'packages:toggle'
  | 'users:manage'
  | 'personas:read'
  | 'personas:write'
  | 'personas:clone'
  | 'chat:use'
  | 'arena:use'
  | 'dashboard:read'
  | 'memories:manage'
  | 'tenants:manage'
  | 'tenants:impersonate'
  | 'packages:publish'
  | 'system:llm-config'
  | 'personas:inspect';
