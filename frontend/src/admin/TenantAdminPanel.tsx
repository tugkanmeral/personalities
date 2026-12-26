import { useState } from 'react';
import { Building2, KeyRound, Package, Pencil, RotateCcw, UserMinus, UserPlus, Users } from 'lucide-react';
import { ApiError, apiJson, apiVoid, errorText, isAbortError } from '@shared/client';
import { formatDate, plural } from '@shared/text';
import { TenantPackage, TenantUser } from '@shared/types';
import { emailError, hasErrors, passwordError, requiredError } from '@shared/validation';
import { useAuth } from '../auth/AuthContext';
import { Field, Notice } from '../components/ui';
import { PasswordField } from './PasswordField';
import {
  AdminCard,
  Badge,
  CheckboxField,
  FormModal,
  IconButton,
  ListStates,
  primaryButtonClass,
  SelectField,
  Switch,
  usePendingKeys,
  useRemoteList,
} from './shared';

interface PanelProps {
  /** Called after a change to which personas the workspace can see. */
  onPersonasChanged: () => void;
  onNotice: (notice: Notice) => void;
}

/** Packages and team of the effective tenant. */
export function TenantAdminPanel({ onPersonasChanged, onNotice }: PanelProps) {
  const { user, selectedTenant, hasPermission } = useAuth();
  const workspaceName = selectedTenant?.name ?? user?.tenantName ?? 'your workspace';

  return (
    <div className="max-w-7xl mx-auto p-6 space-y-6">
      <div>
        <h2 className="text-xl font-bold tracking-tight flex items-center gap-2">
          <Building2 className="w-5 h-5 text-indigo-400" />
          Workspace Admin
        </h2>
        <p className="text-xs text-slate-400 mt-1">Persona packages and team members of {workspaceName}.</p>
      </div>
      {hasPermission('packages:toggle') && (
        <PackagesCard onPersonasChanged={onPersonasChanged} onNotice={onNotice} />
      )}
      {hasPermission('users:manage') && <TeamCard onNotice={onNotice} />}
    </div>
  );
}

// ================= PACKAGES =================

function PackagesCard({ onPersonasChanged, onNotice }: PanelProps) {
  const { items, loading, error, reload, update } = useRemoteList<TenantPackage>('/api/tenant/packages');
  const { pending, run } = usePendingKeys();

  function toggle(pkg: TenantPackage) {
    const enabled = !pkg.isEnabled;
    if (
      !enabled &&
      !window.confirm(
        `Disable ${pkg.displayName}? Its personas disappear from your workspace and existing chats with them become read-only.`
      )
    ) {
      return;
    }
    run(pkg.key, async () => {
      try {
        await apiVoid(`/api/tenant/packages/${encodeURIComponent(pkg.key)}`, { method: 'PUT', body: { enabled } });
      } catch (err) {
        if (isAbortError(err)) return;
        const withdrawn = err instanceof ApiError && err.status === 404;
        onNotice({
          kind: 'error',
          text: withdrawn
            ? `${pkg.displayName} is no longer available to your workspace.`
            : `Could not change ${pkg.displayName}. ${errorText(err)}`,
        });
        if (withdrawn) {
          onPersonasChanged();
          await reload();
        }
        return;
      }
      onPersonasChanged();
      await update((list) => list.map((p) => (p.key === pkg.key ? { ...p, isEnabled: enabled } : p)));
    });
  }

  return (
    <AdminCard
      title="Persona Packages"
      icon={<Package className="w-4 h-4 text-indigo-400" />}
      hint="Switch a package on to make its personas available to everyone in the workspace."
    >
      <ListStates
        count={items && items.length}
        loading={loading}
        error={error}
        onRetry={reload}
        loadingText="Loading packages…"
        emptyText="No packages are available to your workspace yet. Contact the platform administrator."
      >
        <div className="grid grid-cols-1 lg:grid-cols-2 gap-3">
          {items?.map((pkg) => (
            <div
              key={pkg.key}
              className="flex items-start justify-between gap-4 rounded-xl border border-slate-800 bg-slate-950/60 p-4"
            >
              <div className="min-w-0 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-sm font-semibold text-slate-100">{pkg.displayName}</span>
                  <span className="text-[11px] text-sky-300">#{pkg.key}</span>
                  {pkg.category && <Badge tone="slate">{pkg.category}</Badge>}
                </div>
                {pkg.description && <p className="text-xs text-slate-400">{pkg.description}</p>}
                <p className="text-[11px] text-slate-500">{plural(pkg.personaCount, 'persona')}</p>
              </div>
              <Switch
                checked={pkg.isEnabled}
                onToggle={() => toggle(pkg)}
                disabled={pending.has(pkg.key)}
                label={`${pkg.isEnabled ? 'Disable' : 'Enable'} ${pkg.displayName}`}
              />
            </div>
          ))}
        </div>
      </ListStates>
    </AdminCard>
  );
}

// ================= TEAM =================

type TeamDialog = { kind: 'add' } | { kind: 'edit'; user: TenantUser } | { kind: 'reset'; user: TenantUser };

const OWN_ACCESS_HINT = 'You cannot change your own role or access.';

function TeamCard({ onNotice }: { onNotice: (notice: Notice) => void }) {
  const { user: me } = useAuth();
  const { items, loading, error, reload, update } = useRemoteList<TenantUser>('/api/users');
  const { pending, run } = usePendingKeys();
  const [dialog, setDialog] = useState<TeamDialog | null>(null);

  const replaceUser = (saved: TenantUser) => update((list) => list.map((u) => (u.id === saved.id ? saved : u)));

  function setActive(target: TenantUser, isActive: boolean) {
    if (!isActive && !window.confirm(`Deactivate ${target.displayName}? They are signed out and cannot sign in.`)) return;
    run(target.id, async () => {
      try {
        if (isActive) {
          await apiVoid(`/api/users/${target.id}`, {
            method: 'PUT',
            body: { displayName: target.displayName, role: target.role, isActive: true },
          });
        } else {
          await apiVoid(`/api/users/${target.id}`, { method: 'DELETE' });
        }
      } catch (err) {
        if (isAbortError(err)) return;
        onNotice({
          kind: 'error',
          text: `Could not ${isActive ? 'reactivate' : 'deactivate'} ${target.displayName}. ${errorText(err)}`,
        });
        if (err instanceof ApiError && err.status === 404) await reload();
        return;
      }
      await replaceUser({ ...target, isActive });
    });
  }

  return (
    <AdminCard
      title="Team"
      icon={<Users className="w-4 h-4 text-indigo-400" />}
      hint="Managers can edit personas, packages and the team. Users can chat and ask questions."
      action={
        <button type="button" onClick={() => setDialog({ kind: 'add' })} className={`${primaryButtonClass} shrink-0`}>
          <UserPlus className="w-3.5 h-3.5" />
          Add User
        </button>
      }
    >
      <ListStates
        count={items && items.length}
        loading={loading}
        error={error}
        onRetry={reload}
        loadingText="Loading team…"
        emptyText="No team members yet. Add the first user."
      >
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead>
              <tr className="text-slate-500 text-left border-b border-slate-800">
                <th className="py-2 pr-3 font-medium">Name</th>
                <th className="py-2 px-3 font-medium">Role</th>
                <th className="py-2 px-3 font-medium">Status</th>
                <th className="py-2 px-3 font-medium">Last login</th>
                <th className="py-2 px-3 font-medium">Created</th>
                <th className="py-2 pl-3 font-medium text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {items?.map((u) => {
                const isMe = u.id === me?.id;
                return (
                  <tr
                    key={u.id}
                    className={`border-b border-slate-800/60 hover:bg-slate-800/30 ${u.isActive ? '' : 'opacity-60'}`}
                  >
                    <td className="py-2 pr-3">
                      <div className="max-w-xs">
                        <p className="text-slate-200 font-medium truncate" title={u.displayName}>
                          {u.displayName}
                          {isMe && <span className="text-slate-500 font-normal"> (you)</span>}
                        </p>
                        <p className="text-slate-500 truncate" title={u.email}>
                          {u.email}
                        </p>
                      </div>
                    </td>
                    <td className="py-2 px-3">
                      <Badge tone={u.role === 'manager' ? 'indigo' : 'slate'}>
                        {u.role === 'manager' ? 'Manager' : 'User'}
                      </Badge>
                    </td>
                    <td className="py-2 px-3">
                      <Badge tone={u.isActive ? 'emerald' : 'amber'}>{u.isActive ? 'Active' : 'Inactive'}</Badge>
                    </td>
                    <td className="py-2 px-3 text-slate-400">
                      {u.lastLoginAtUtc ? formatDate(u.lastLoginAtUtc) : 'Never'}
                    </td>
                    <td className="py-2 px-3 text-slate-400">{formatDate(u.createdAtUtc)}</td>
                    <td className="py-2 pl-3">
                      <div className="flex items-center justify-end gap-1">
                        <IconButton label={`Edit ${u.displayName}`} onClick={() => setDialog({ kind: 'edit', user: u })}>
                          <Pencil className="w-3.5 h-3.5" />
                        </IconButton>
                        {!isMe && (
                          <IconButton
                            label={`Reset password of ${u.displayName}`}
                            onClick={() => setDialog({ kind: 'reset', user: u })}
                          >
                            <KeyRound className="w-3.5 h-3.5" />
                          </IconButton>
                        )}
                        {u.isActive ? (
                          <IconButton
                            label={`Deactivate ${u.displayName}`}
                            onClick={() => setActive(u, false)}
                            disabled={isMe || pending.has(u.id)}
                            disabledReason={isMe ? OWN_ACCESS_HINT : undefined}
                            danger
                          >
                            <UserMinus className="w-3.5 h-3.5" />
                          </IconButton>
                        ) : (
                          <IconButton
                            label={`Reactivate ${u.displayName}`}
                            onClick={() => setActive(u, true)}
                            disabled={pending.has(u.id)}
                          >
                            <RotateCcw className="w-3.5 h-3.5" />
                          </IconButton>
                        )}
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      </ListStates>

      {dialog?.kind === 'add' && (
        <AddUserModal
          onClose={() => setDialog(null)}
          onCreated={(created) => {
            onNotice({ kind: 'success', text: `${created.displayName} was added and can sign in now.` });
            update((list) => [created, ...list]);
          }}
        />
      )}
      {dialog?.kind === 'edit' && (
        <EditUserModal
          user={dialog.user}
          isMe={dialog.user.id === me?.id}
          onClose={() => setDialog(null)}
          onSaved={replaceUser}
        />
      )}
      {dialog?.kind === 'reset' && (
        <ResetPasswordModal
          user={dialog.user}
          onClose={() => setDialog(null)}
          onDone={() =>
            onNotice({ kind: 'success', text: `${dialog.user.displayName} must sign in with the new password.` })
          }
        />
      )}
    </AdminCard>
  );
}

function AddUserModal({ onClose, onCreated }: { onClose: () => void; onCreated: (user: TenantUser) => void }) {
  const [email, setEmail] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [role, setRole] = useState<TenantUser['role']>('user');
  const [errors, setErrors] = useState<{ email?: string; displayName?: string; password?: string }>({});

  function validate() {
    const found = {
      email: emailError(email),
      displayName: requiredError(displayName),
      password: passwordError(password),
    };
    setErrors(found);
    return !hasErrors(found);
  }

  return (
    <FormModal
      title="Add user"
      submitLabel="Add user"
      onClose={onClose}
      validate={validate}
      onSubmit={async () => {
        onCreated(
          await apiJson<TenantUser>('/api/users', {
            method: 'POST',
            body: { email: email.trim(), displayName: displayName.trim(), password, role },
          })
        );
      }}
    >
      <Field
        label="Email"
        type="email"
        autoComplete="off"
        autoFocus
        value={email}
        onChange={(e) => setEmail(e.target.value)}
        error={errors.email}
      />
      <Field
        label="Display name"
        autoComplete="off"
        value={displayName}
        onChange={(e) => setDisplayName(e.target.value)}
        error={errors.displayName}
      />
      <PasswordField label="Initial password" value={password} onChange={setPassword} error={errors.password} />
      <SelectField label="Role" value={role} onChange={(e) => setRole(e.target.value as TenantUser['role'])}>
        <option value="user">User</option>
        <option value="manager">Manager</option>
      </SelectField>
    </FormModal>
  );
}

interface EditUserModalProps {
  user: TenantUser;
  isMe: boolean;
  onClose: () => void;
  onSaved: (user: TenantUser) => void;
}

function EditUserModal({ user, isMe, onClose, onSaved }: EditUserModalProps) {
  const [displayName, setDisplayName] = useState(user.displayName);
  const [role, setRole] = useState(user.role);
  const [isActive, setIsActive] = useState(user.isActive);
  const [nameError, setNameError] = useState<string>();

  return (
    <FormModal
      title="Edit user"
      submitLabel="Save"
      onClose={onClose}
      validate={() => {
        const found = requiredError(displayName);
        setNameError(found);
        return !found;
      }}
      onSubmit={async () => {
        onSaved(
          await apiJson<TenantUser>(`/api/users/${user.id}`, {
            method: 'PUT',
            body: { displayName: displayName.trim(), role, isActive },
          })
        );
      }}
    >
      <p className="text-xs text-slate-400">{user.email}</p>
      <Field
        label="Display name"
        autoComplete="off"
        autoFocus
        value={displayName}
        onChange={(e) => setDisplayName(e.target.value)}
        error={nameError}
      />
      <SelectField
        label="Role"
        value={role}
        onChange={(e) => setRole(e.target.value as TenantUser['role'])}
        disabled={isMe}
        title={isMe ? OWN_ACCESS_HINT : undefined}
        hint={isMe ? OWN_ACCESS_HINT : 'Changing the role or access signs the user out.'}
      >
        <option value="user">User</option>
        <option value="manager">Manager</option>
      </SelectField>
      <CheckboxField
        label="Active (can sign in)"
        checked={isActive}
        onChange={setIsActive}
        disabled={isMe}
        title={isMe ? OWN_ACCESS_HINT : undefined}
      />
    </FormModal>
  );
}

function ResetPasswordModal({ user, onClose, onDone }: { user: TenantUser; onClose: () => void; onDone: () => void }) {
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string>();

  return (
    <FormModal
      title="Reset password"
      submitLabel="Reset password"
      onClose={onClose}
      validate={() => {
        const found = passwordError(password);
        setError(found);
        return !found;
      }}
      onSubmit={async () => {
        await apiVoid(`/api/users/${user.id}/reset-password`, { method: 'POST', body: { newPassword: password } });
        onDone();
      }}
    >
      <p className="text-xs text-slate-400">
        New password for {user.displayName} ({user.email}). Signs the user out everywhere.
      </p>
      <PasswordField label="New password" value={password} onChange={setPassword} error={error} />
    </FormModal>
  );
}
