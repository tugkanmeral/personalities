import { useEffect, useState } from 'react';
import {
  Building2,
  Globe,
  LogIn,
  Package,
  PauseCircle,
  Pencil,
  PlayCircle,
  Plus,
  UserPlus,
} from 'lucide-react';
import { apiJson, apiVoid, errorText, isAbortError } from '@shared/client';
import { formatDate, KEBAB_CASE, MAX_KEY_LENGTH, plural, toKebabCase } from '@shared/text';
import { PersonaPackage, Tenant } from '@shared/types';
import { emailError, hasErrors, passwordError, requiredError } from '@shared/validation';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner, Field, Notice } from '../components/ui';
import { PasswordField } from './PasswordField';
import {
  AdminCard,
  Badge,
  CheckboxField,
  FormModal,
  IconButton,
  ListStates,
  primaryButtonClass,
  RemoteList,
  secondaryButtonClass,
  Switch,
  usePendingKeys,
  useRemoteList,
} from './shared';

interface PanelProps {
  /** Called when the change affects the personas of the workspace that is open right now. */
  onPersonasChanged: () => void;
  onNotice: (notice: Notice) => void;
}

type SubTab = 'tenants' | 'packages';

// Platform data does not depend on the selected tenant, so no call here sends its header.
const PLATFORM = { tenantId: null } as const;

/** Tenants and global packages. */
export function PlatformAdminPanel({ onPersonasChanged, onNotice }: PanelProps) {
  const { hasPermission } = useAuth();
  const canManageTenants = hasPermission('tenants:manage');
  const canPublish = hasPermission('packages:publish');
  const [requestedTab, setRequestedTab] = useState<SubTab>('tenants');
  const packages = useRemoteList<PersonaPackage>(canPublish ? '/api/packages' : null, null);

  const subTabs: SubTab[] = [...(canManageTenants ? ['tenants' as const] : []), ...(canPublish ? ['packages' as const] : [])];
  const subTab = subTabs.includes(requestedTab) ? requestedTab : subTabs[0];

  return (
    <div className="max-w-7xl mx-auto p-6 space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="text-xl font-bold tracking-tight flex items-center gap-2">
            <Globe className="w-5 h-5 text-indigo-400" />
            Platform Admin
          </h2>
          <p className="text-xs text-slate-400 mt-1">Customer tenants and the persona packages they can use.</p>
        </div>
        <div className="flex border border-slate-800 rounded-xl bg-slate-950/60 p-1.5 gap-1">
          {subTabs.map((tab) => (
            <button
              key={tab}
              type="button"
              onClick={() => setRequestedTab(tab)}
              aria-pressed={subTab === tab}
              className={`flex items-center justify-center gap-1.5 px-4 py-1.5 rounded-lg text-xs font-medium ${
                subTab === tab ? 'bg-indigo-600 text-white' : 'text-slate-400 hover:text-slate-200'
              }`}
            >
              {tab === 'tenants' ? <Building2 className="w-3.5 h-3.5" /> : <Package className="w-3.5 h-3.5" />}
              {tab === 'tenants' ? 'Tenants' : 'Packages'}
            </button>
          ))}
        </div>
      </div>
      {subTab === 'tenants' && (
        <TenantsCard
          packages={canPublish ? packages : null}
          onPersonasChanged={onPersonasChanged}
          onNotice={onNotice}
        />
      )}
      {subTab === 'packages' && (
        <PackagesCard packages={packages} onPersonasChanged={onPersonasChanged} onNotice={onNotice} />
      )}
    </div>
  );
}

// ================= TENANTS =================

type TenantDialog =
  | { kind: 'new' }
  | { kind: 'edit'; tenant: Tenant }
  | { kind: 'packages'; tenant: Tenant }
  | { kind: 'manager'; tenant: Tenant };

interface TenantsCardProps extends PanelProps {
  /** null when the caller may not list packages. */
  packages: RemoteList<PersonaPackage> | null;
}

const limitText = (limit: number) => (limit === 0 ? '∞' : String(limit));

function TenantsCard({ packages, onPersonasChanged, onNotice }: TenantsCardProps) {
  const { tenants, tenantsLoading, tenantsError, reloadTenants, selectedTenant, selectTenant, hasPermission } =
    useAuth();
  const { pending, run } = usePendingKeys();
  const [dialog, setDialog] = useState<TenantDialog | null>(null);

  // The list was loaded at sign-in; user counts and limits may have changed since.
  useEffect(() => {
    reloadTenants();
  }, [reloadTenants]);

  function toggleStatus(tenant: Tenant) {
    const suspend = tenant.status === 'Active';
    if (
      suspend &&
      !window.confirm(
        // No number: users may have been added since the list was loaded.
        `Suspend ${tenant.name}? All its users will be signed out and cannot sign in until you activate it again.`
      )
    ) {
      return;
    }
    run(tenant.id, async () => {
      try {
        await apiVoid(`/api/tenants/${tenant.id}`, {
          ...PLATFORM,
          method: 'PUT',
          body: {
            name: tenant.name,
            status: suspend ? 'Suspended' : 'Active',
            plan: tenant.plan,
            maxUsers: tenant.maxUsers,
            maxCustomPersonas: tenant.maxCustomPersonas,
          },
        });
      } catch (err) {
        if (isAbortError(err)) return;
        onNotice({
          kind: 'error',
          text: `Could not ${suspend ? 'suspend' : 'activate'} ${tenant.name}. ${errorText(err)}`,
        });
        return;
      }
      await reloadTenants();
    });
  }

  return (
    <AdminCard
      title="Tenants"
      icon={<Building2 className="w-4 h-4 text-indigo-400" />}
      hint="Open a workspace to manage its team and personas."
      action={
        <button type="button" onClick={() => setDialog({ kind: 'new' })} className={`${primaryButtonClass} shrink-0`}>
          <Plus className="w-3.5 h-3.5" />
          New Tenant
        </button>
      }
    >
      <ListStates
        count={tenants.length > 0 ? tenants.length : tenantsLoading || tenantsError ? null : 0}
        loading={tenantsLoading}
        error={tenantsError}
        onRetry={reloadTenants}
        loadingText="Loading tenants…"
        emptyText="No tenants yet. Create the first one."
      >
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead>
              <tr className="text-slate-500 text-left border-b border-slate-800">
                <th className="py-2 pr-3 font-medium">Tenant</th>
                <th className="py-2 px-3 font-medium">Status</th>
                <th className="py-2 px-3 font-medium">Plan</th>
                <th className="py-2 px-3 font-medium text-right">Users</th>
                <th className="py-2 px-3 font-medium text-right">Custom personas</th>
                <th className="py-2 px-3 font-medium text-right" title="Enabled by the tenant / allowed by you">
                  Packages
                </th>
                <th className="py-2 px-3 font-medium">Created</th>
                <th className="py-2 pl-3 font-medium text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {tenants.map((t) => (
                <tr key={t.id} className="border-b border-slate-800/60 hover:bg-slate-800/30">
                  <td className="py-2 pr-3">
                    <div className="max-w-xs">
                      <p className="text-slate-200 font-medium truncate" title={t.name}>
                        {t.name}
                      </p>
                      <p className="text-slate-500 truncate">{t.slug}</p>
                    </div>
                  </td>
                  <td className="py-2 px-3">
                    {t.isSystem ? (
                      <Badge tone="indigo">System</Badge>
                    ) : (
                      <Badge tone={t.status === 'Active' ? 'emerald' : 'amber'}>{t.status}</Badge>
                    )}
                  </td>
                  <td className="py-2 px-3 text-slate-400">{t.plan || '–'}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200">
                    {t.userCount}/{limitText(t.maxUsers)}
                  </td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200" title="Limit">
                    {limitText(t.maxCustomPersonas)}
                  </td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200">
                    {t.enabledPackageKeys.length}/{t.allowedPackageKeys.length}
                  </td>
                  <td className="py-2 px-3 text-slate-400">{formatDate(t.createdAtUtc)}</td>
                  <td className="py-2 pl-3">
                    <div className="flex items-center justify-end gap-1">
                      {!t.isSystem && hasPermission('tenants:impersonate') && (
                        <IconButton
                          label={`Open workspace of ${t.name}`}
                          onClick={() => selectTenant({ id: t.id, name: t.name })}
                          disabled={selectedTenant?.id === t.id}
                          disabledReason="This workspace is already open."
                        >
                          <LogIn className="w-3.5 h-3.5" />
                        </IconButton>
                      )}
                      <IconButton label={`Edit ${t.name}`} onClick={() => setDialog({ kind: 'edit', tenant: t })}>
                        <Pencil className="w-3.5 h-3.5" />
                      </IconButton>
                      {!t.isSystem && (
                        <>
                          {packages && (
                            <IconButton
                              label={`Allowed packages of ${t.name}`}
                              onClick={() => setDialog({ kind: 'packages', tenant: t })}
                            >
                              <Package className="w-3.5 h-3.5" />
                            </IconButton>
                          )}
                          <IconButton
                            label={`Add manager to ${t.name}`}
                            onClick={() => setDialog({ kind: 'manager', tenant: t })}
                          >
                            <UserPlus className="w-3.5 h-3.5" />
                          </IconButton>
                          <IconButton
                            label={`${t.status === 'Active' ? 'Suspend' : 'Activate'} ${t.name}`}
                            onClick={() => toggleStatus(t)}
                            disabled={pending.has(t.id)}
                            danger={t.status === 'Active'}
                          >
                            {t.status === 'Active' ? (
                              <PauseCircle className="w-3.5 h-3.5" />
                            ) : (
                              <PlayCircle className="w-3.5 h-3.5" />
                            )}
                          </IconButton>
                        </>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </ListStates>

      {dialog?.kind === 'new' && (
        <NewTenantModal
          packages={packages}
          onClose={() => setDialog(null)}
          onCreated={(created) => {
            onNotice({ kind: 'success', text: `${created.name} was created. Its first manager can sign in now and switch on packages for the workspace.` });
            reloadTenants();
          }}
        />
      )}
      {dialog?.kind === 'edit' && (
        <EditTenantModal tenant={dialog.tenant} onClose={() => setDialog(null)} onSaved={reloadTenants} />
      )}
      {dialog?.kind === 'packages' && packages && (
        <AllowedPackagesModal
          tenant={dialog.tenant}
          packages={packages}
          onClose={() => setDialog(null)}
          onSaved={() => {
            reloadTenants();
            if (selectedTenant?.id === dialog.tenant.id) onPersonasChanged();
          }}
        />
      )}
      {dialog?.kind === 'manager' && (
        <AddManagerModal
          tenant={dialog.tenant}
          onClose={() => setDialog(null)}
          onCreated={(name) => {
            onNotice({ kind: 'success', text: `${name} was added as a manager of ${dialog.tenant.name}.` });
            reloadTenants();
          }}
        />
      )}
    </AdminCard>
  );
}

interface PackageChecklistProps {
  packages: RemoteList<PersonaPackage>;
  selected: string[];
  onChange: (keys: string[]) => void;
  /** Keys the tenant has switched on. */
  enabledKeys?: string[];
}

function PackageChecklist({ packages, selected, onChange, enabledKeys = [] }: PackageChecklistProps) {
  if (!packages.items) {
    return packages.error ? (
      <ErrorBanner>
        <div className="flex items-center justify-between gap-3">
          <span>{packages.error}</span>
          <button type="button" onClick={packages.reload} disabled={packages.loading} className={secondaryButtonClass}>
            Retry
          </button>
        </div>
      </ErrorBanner>
    ) : (
      <p className="text-xs text-slate-500">Loading packages…</p>
    );
  }
  if (packages.items.length === 0) return <p className="text-xs text-slate-500">No packages exist yet.</p>;

  return (
    <div className="space-y-2 max-h-56 overflow-y-auto rounded-xl bg-slate-950 border border-slate-800 p-3">
      {packages.items.map((p) => (
        <CheckboxField
          key={p.key}
          checked={selected.includes(p.key)}
          onChange={(checked) => onChange(checked ? [...selected, p.key] : selected.filter((key) => key !== p.key))}
          label={
            <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
              <span>{p.displayName}</span>
              <span className="text-[11px] text-sky-300">#{p.key}</span>
              {enabledKeys.includes(p.key) && <Badge tone="emerald">Enabled by tenant</Badge>}
              {!p.isPublished && <span className="text-[11px] text-slate-500">not visible until published</span>}
            </span>
          }
        />
      ))}
    </div>
  );
}

// ----- Limits -----

const LIMIT_HINT = '0 = unlimited';

function limitError(value: string): string | undefined {
  return /^\d{1,9}$/.test(value.trim()) ? undefined : 'Enter a whole number, 0 or more.';
}

interface LimitFieldsProps {
  maxUsers: string;
  onMaxUsers: (value: string) => void;
  maxCustomPersonas: string;
  onMaxCustomPersonas: (value: string) => void;
  errors: { maxUsers?: string; maxCustomPersonas?: string };
}

function LimitFields({ maxUsers, onMaxUsers, maxCustomPersonas, onMaxCustomPersonas, errors }: LimitFieldsProps) {
  return (
    <div className="grid grid-cols-2 gap-4">
      <Field
        label="Max users"
        inputMode="numeric"
        value={maxUsers}
        onChange={(e) => onMaxUsers(e.target.value)}
        error={errors.maxUsers}
        hint={LIMIT_HINT}
      />
      <Field
        label="Max custom personas"
        inputMode="numeric"
        value={maxCustomPersonas}
        onChange={(e) => onMaxCustomPersonas(e.target.value)}
        error={errors.maxCustomPersonas}
        hint={LIMIT_HINT}
      />
    </div>
  );
}

// ----- Manager account -----

interface ManagerDraft {
  email: string;
  displayName: string;
  password: string;
}

const EMPTY_MANAGER: ManagerDraft = { email: '', displayName: '', password: '' };

function managerErrors(draft: ManagerDraft) {
  return {
    email: emailError(draft.email),
    displayName: requiredError(draft.displayName),
    password: passwordError(draft.password),
  };
}

function managerBody(draft: ManagerDraft): ManagerDraft {
  return { email: draft.email.trim(), displayName: draft.displayName.trim(), password: draft.password };
}

interface ManagerFieldsProps {
  draft: ManagerDraft;
  onChange: (draft: ManagerDraft) => void;
  errors: Partial<ManagerDraft>;
}

function ManagerFields({ draft, onChange, errors }: ManagerFieldsProps) {
  return (
    <>
      <Field
        label="Manager email"
        type="email"
        autoComplete="off"
        value={draft.email}
        onChange={(e) => onChange({ ...draft, email: e.target.value })}
        error={errors.email}
      />
      <Field
        label="Manager display name"
        autoComplete="off"
        value={draft.displayName}
        onChange={(e) => onChange({ ...draft, displayName: e.target.value })}
        error={errors.displayName}
      />
      <PasswordField
        label="Initial password"
        value={draft.password}
        onChange={(password) => onChange({ ...draft, password })}
        error={errors.password}
      />
    </>
  );
}

// ----- Dialogs -----

interface NewTenantModalProps {
  packages: RemoteList<PersonaPackage> | null;
  onClose: () => void;
  onCreated: (tenant: Tenant) => void;
}

interface NewTenantErrors extends Partial<ManagerDraft> {
  name?: string;
  slug?: string;
  maxUsers?: string;
  maxCustomPersonas?: string;
}

function NewTenantModal({ packages, onClose, onCreated }: NewTenantModalProps) {
  const [name, setName] = useState('');
  // null: still derived from the name
  const [ownSlug, setOwnSlug] = useState<string | null>(null);
  const [plan, setPlan] = useState('standard');
  const [maxUsers, setMaxUsers] = useState('10');
  const [maxCustomPersonas, setMaxCustomPersonas] = useState('0');
  // null: untouched, so the default packages apply even when the list arrives after the dialog opened
  const [ownKeys, setOwnKeys] = useState<string[] | null>(null);
  const [manager, setManager] = useState(EMPTY_MANAGER);
  const [errors, setErrors] = useState<NewTenantErrors>({});

  const slug = ownSlug ?? toKebabCase(name);
  const defaultKeys = packages?.items?.filter((p) => p.isDefaultIncluded).map((p) => p.key);
  const allowedPackageKeys = ownKeys ?? defaultKeys;

  function validate() {
    const found: NewTenantErrors = {
      name: requiredError(name),
      slug: slugError(slug),
      maxUsers: limitError(maxUsers),
      maxCustomPersonas: limitError(maxCustomPersonas),
      ...managerErrors(manager),
    };
    setErrors(found);
    return !hasErrors(found);
  }

  return (
    <FormModal
      title="New tenant"
      submitLabel="Create tenant"
      onClose={onClose}
      validate={validate}
      onSubmit={async () => {
        onCreated(
          await apiJson<Tenant>('/api/tenants', {
            ...PLATFORM,
            method: 'POST',
            body: {
              name: name.trim(),
              slug,
              plan: plan.trim(),
              maxUsers: Number(maxUsers),
              maxCustomPersonas: Number(maxCustomPersonas),
              // Without a loaded list the server applies its own defaults.
              allowedPackageKeys,
              manager: managerBody(manager),
            },
          })
        );
      }}
    >
      <Field label="Name" autoFocus value={name} onChange={(e) => setName(e.target.value)} error={errors.name} />
      <Field
        label="Slug"
        value={slug}
        maxLength={MAX_KEY_LENGTH}
        onChange={(e) => setOwnSlug(e.target.value)}
        error={errors.slug}
        hint="Lower-case letters, digits and hyphens. Cannot be changed later."
      />
      <Field label="Plan" value={plan} onChange={(e) => setPlan(e.target.value)} />
      <LimitFields
        maxUsers={maxUsers}
        onMaxUsers={setMaxUsers}
        maxCustomPersonas={maxCustomPersonas}
        onMaxCustomPersonas={setMaxCustomPersonas}
        errors={errors}
      />
      {packages && (
        <div>
          <p className="text-xs text-slate-400 mb-1">Allowed packages</p>
          <PackageChecklist packages={packages} selected={allowedPackageKeys ?? []} onChange={setOwnKeys} />
          <p className="text-[11px] text-slate-500 mt-1">
            All packages start switched off. The tenant's manager switches allowed ones on for the users.
          </p>
        </div>
      )}
      <div className="border-t border-slate-800 pt-4 space-y-4">
        <p className="text-xs font-semibold text-slate-300">First manager</p>
        <ManagerFields draft={manager} onChange={setManager} errors={errors} />
      </div>
    </FormModal>
  );
}

function slugError(slug: string): string | undefined {
  return KEBAB_CASE.test(slug) && slug.length <= MAX_KEY_LENGTH
    ? undefined
    : 'Use lower-case letters, digits and single hyphens.';
}

function EditTenantModal({ tenant, onClose, onSaved }: { tenant: Tenant; onClose: () => void; onSaved: () => void }) {
  const [name, setName] = useState(tenant.name);
  const [plan, setPlan] = useState(tenant.plan);
  const [maxUsers, setMaxUsers] = useState(String(tenant.maxUsers));
  const [maxCustomPersonas, setMaxCustomPersonas] = useState(String(tenant.maxCustomPersonas));
  const [errors, setErrors] = useState<{ name?: string; maxUsers?: string; maxCustomPersonas?: string }>({});

  function validate() {
    const found = {
      name: requiredError(name),
      maxUsers: limitError(maxUsers),
      maxCustomPersonas: limitError(maxCustomPersonas),
    };
    setErrors(found);
    return !hasErrors(found);
  }

  return (
    <FormModal
      title="Edit tenant"
      submitLabel="Save"
      onClose={onClose}
      validate={validate}
      onSubmit={async () => {
        await apiVoid(`/api/tenants/${tenant.id}`, {
          ...PLATFORM,
          method: 'PUT',
          body: {
            name: name.trim(),
            status: tenant.status,
            plan: plan.trim(),
            maxUsers: Number(maxUsers),
            maxCustomPersonas: Number(maxCustomPersonas),
          },
        });
        onSaved();
      }}
    >
      <p className="text-xs text-slate-400">Slug: {tenant.slug}</p>
      <Field label="Name" autoFocus value={name} onChange={(e) => setName(e.target.value)} error={errors.name} />
      <Field label="Plan" value={plan} onChange={(e) => setPlan(e.target.value)} />
      <LimitFields
        maxUsers={maxUsers}
        onMaxUsers={setMaxUsers}
        maxCustomPersonas={maxCustomPersonas}
        onMaxCustomPersonas={setMaxCustomPersonas}
        errors={errors}
      />
      <p className="text-[11px] text-slate-500">A limit below the current usage only blocks new entries.</p>
    </FormModal>
  );
}

interface AllowedPackagesModalProps {
  tenant: Tenant;
  packages: RemoteList<PersonaPackage>;
  onClose: () => void;
  onSaved: () => void;
}

function AllowedPackagesModal({ tenant, packages, onClose, onSaved }: AllowedPackagesModalProps) {
  const [keys, setKeys] = useState(tenant.allowedPackageKeys);
  const removedEnabled = tenant.enabledPackageKeys.filter((key) => !keys.includes(key));

  return (
    <FormModal
      title={`Allowed packages of ${tenant.name}`}
      submitLabel="Save"
      onClose={onClose}
      // Nothing can have been chosen before the list is there.
      validate={() => packages.items !== null}
      onSubmit={async () => {
        await apiVoid(`/api/tenants/${tenant.id}/allowed-packages`, {
          ...PLATFORM,
          method: 'PUT',
          body: { packageKeys: keys },
        });
        onSaved();
      }}
    >
      <p className="text-xs text-slate-400">
        The tenant's managers can switch allowed packages on and off in their workspace.
      </p>
      <PackageChecklist
        packages={packages}
        selected={keys}
        onChange={setKeys}
        enabledKeys={tenant.enabledPackageKeys}
      />
      {removedEnabled.length > 0 && (
        <p className="text-xs text-amber-300">
          {tenant.name} is using {removedEnabled.map((key) => `#${key}`).join(', ')}. Its personas disappear from the
          workspace and existing chats with them become read-only.
        </p>
      )}
    </FormModal>
  );
}

interface AddManagerModalProps {
  tenant: Tenant;
  onClose: () => void;
  onCreated: (displayName: string) => void;
}

function AddManagerModal({ tenant, onClose, onCreated }: AddManagerModalProps) {
  const [manager, setManager] = useState(EMPTY_MANAGER);
  const [errors, setErrors] = useState<Partial<ManagerDraft>>({});

  return (
    <FormModal
      title={`Add manager to ${tenant.name}`}
      submitLabel="Add manager"
      onClose={onClose}
      validate={() => {
        const found = managerErrors(manager);
        setErrors(found);
        return !hasErrors(found);
      }}
      onSubmit={async () => {
        const body = managerBody(manager);
        await apiVoid(`/api/tenants/${tenant.id}/managers`, { ...PLATFORM, method: 'POST', body });
        onCreated(body.displayName);
      }}
    >
      <ManagerFields draft={manager} onChange={setManager} errors={errors} />
    </FormModal>
  );
}

// ================= PACKAGES =================

interface PackagesCardProps extends PanelProps {
  packages: RemoteList<PersonaPackage>;
}

function PackagesCard({ packages, onPersonasChanged, onNotice }: PackagesCardProps) {
  const { items, loading, error, reload, update } = packages;
  const { selectedTenant } = useAuth();
  const { pending, run } = usePendingKeys();
  // 'new', or the package being edited
  const [dialog, setDialog] = useState<'new' | PersonaPackage | null>(null);

  function togglePublished(pkg: PersonaPackage) {
    const published = !pkg.isPublished;
    if (
      !published &&
      !window.confirm(
        `Unpublish ${pkg.displayName}? Every tenant loses access to its ${plural(pkg.personaCount, 'persona')} and related chats become read-only.`
      )
    ) {
      return;
    }
    run(pkg.key, async () => {
      try {
        await apiVoid(`/api/packages/${encodeURIComponent(pkg.key)}/publish`, {
          ...PLATFORM,
          method: 'PUT',
          body: { published },
        });
      } catch (err) {
        if (isAbortError(err)) return;
        onNotice({
          kind: 'error',
          text: `Could not ${published ? 'publish' : 'unpublish'} ${pkg.displayName}. ${errorText(err)}`,
        });
        return;
      }
      if (selectedTenant) onPersonasChanged();
      await update((list) => list.map((p) => (p.key === pkg.key ? { ...p, isPublished: published } : p)));
    });
  }

  return (
    <AdminCard
      title="Persona Packages"
      icon={<Package className="w-4 h-4 text-indigo-400" />}
      hint="A package contains every global persona that carries its key as a label. Assign personas in the Persona Studio."
      action={
        <button type="button" onClick={() => setDialog('new')} className={`${primaryButtonClass} shrink-0`}>
          <Plus className="w-3.5 h-3.5" />
          New Package
        </button>
      }
    >
      <ListStates
        count={items && items.length}
        loading={loading}
        error={error}
        onRetry={reload}
        loadingText="Loading packages…"
        emptyText="No packages yet. Create the first one."
      >
        <div className="overflow-x-auto">
          <table className="w-full text-xs">
            <thead>
              <tr className="text-slate-500 text-left border-b border-slate-800">
                <th className="py-2 pr-3 font-medium">Package</th>
                <th className="py-2 px-3 font-medium">Category</th>
                <th className="py-2 px-3 font-medium text-right">Personas</th>
                <th className="py-2 px-3 font-medium">Allowed by default</th>
                <th className="py-2 px-3 font-medium">Published</th>
                <th className="py-2 px-3 font-medium">Updated</th>
                <th className="py-2 pl-3 font-medium text-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {items?.map((p) => (
                <tr key={p.key} className="border-b border-slate-800/60 hover:bg-slate-800/30">
                  <td className="py-2 pr-3">
                    <div className="max-w-sm">
                      <p className="text-slate-200 font-medium truncate" title={p.description || p.displayName}>
                        {p.displayName}
                      </p>
                      <p className="text-sky-300 truncate">#{p.key}</p>
                      {p.isPublished && p.personaCount === 0 && (
                        <p className="text-[11px] text-amber-300">Published, but no persona carries this label yet.</p>
                      )}
                    </div>
                  </td>
                  <td className="py-2 px-3 text-slate-400">{p.category || '–'}</td>
                  <td className="py-2 px-3 text-right font-mono text-slate-200">{p.personaCount}</td>
                  <td className="py-2 px-3 text-slate-400">{p.isDefaultIncluded ? 'Yes' : 'No'}</td>
                  <td className="py-2 px-3">
                    <Switch
                      checked={p.isPublished}
                      onToggle={() => togglePublished(p)}
                      disabled={pending.has(p.key)}
                      label={`${p.isPublished ? 'Unpublish' : 'Publish'} ${p.displayName}`}
                    />
                  </td>
                  <td className="py-2 px-3 text-slate-400">{formatDate(p.updatedAtUtc)}</td>
                  <td className="py-2 pl-3">
                    <div className="flex justify-end">
                      <IconButton label={`Edit ${p.displayName}`} onClick={() => setDialog(p)}>
                        <Pencil className="w-3.5 h-3.5" />
                      </IconButton>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </ListStates>

      {dialog && (
        <PackageModal
          pkg={dialog === 'new' ? null : dialog}
          onClose={() => setDialog(null)}
          onSaved={(saved) => {
            const isNew = dialog === 'new';
            update((list) => (isNew ? [saved, ...list] : list.map((p) => (p.key === saved.key ? saved : p))));
          }}
        />
      )}
    </AdminCard>
  );
}

interface PackageModalProps {
  /** null creates a new package. */
  pkg: PersonaPackage | null;
  onClose: () => void;
  onSaved: (pkg: PersonaPackage) => void;
}

function PackageModal({ pkg, onClose, onSaved }: PackageModalProps) {
  const [key, setKey] = useState(pkg?.key ?? '');
  const [displayName, setDisplayName] = useState(pkg?.displayName ?? '');
  const [description, setDescription] = useState(pkg?.description ?? '');
  const [category, setCategory] = useState(pkg?.category ?? '');
  const [isDefaultIncluded, setIsDefaultIncluded] = useState(pkg?.isDefaultIncluded ?? false);
  const [errors, setErrors] = useState<{ key?: string; displayName?: string }>({});

  function validate() {
    const found = { key: pkg ? undefined : slugError(key), displayName: requiredError(displayName) };
    setErrors(found);
    return !hasErrors(found);
  }

  return (
    <FormModal
      title={pkg ? 'Edit package' : 'New package'}
      submitLabel={pkg ? 'Save' : 'Create package'}
      onClose={onClose}
      validate={validate}
      onSubmit={async () => {
        const details = {
          displayName: displayName.trim(),
          description: description.trim(),
          category: category.trim(),
          isDefaultIncluded,
        };
        onSaved(
          pkg
            ? await apiJson<PersonaPackage>(`/api/packages/${encodeURIComponent(pkg.key)}`, {
                ...PLATFORM,
                method: 'PUT',
                body: details,
              })
            : await apiJson<PersonaPackage>('/api/packages', {
                ...PLATFORM,
                method: 'POST',
                body: { key, ...details },
              })
        );
      }}
    >
      <Field
        label="Key"
        autoFocus={!pkg}
        value={key}
        maxLength={MAX_KEY_LENGTH}
        onChange={(e) => setKey(e.target.value)}
        disabled={!!pkg}
        error={errors.key}
        hint="Equals the persona label. Cannot be changed later."
      />
      <Field
        label="Display name"
        autoFocus={!!pkg}
        value={displayName}
        onChange={(e) => setDisplayName(e.target.value)}
        error={errors.displayName}
      />
      <Field label="Description" value={description} onChange={(e) => setDescription(e.target.value)} />
      <Field label="Category" value={category} onChange={(e) => setCategory(e.target.value)} />
      <CheckboxField
        label="Allowed by default in new tenants"
        checked={isDefaultIncluded}
        onChange={setIsDefaultIncluded}
      />
      {!pkg && <p className="text-[11px] text-slate-500">A new package stays hidden until you publish it.</p>}
    </FormModal>
  );
}
