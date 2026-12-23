import { useRef, useState } from 'react';
import { Building2, Check, ChevronDown, Globe } from 'lucide-react';
import { useAuth } from '../auth/AuthContext';
import { useDismiss } from './ui';

const FILTER_THRESHOLD = 8;

/** Lets a platform admin work inside a customer tenant. The button colour always shows where writes go. */
export function TenantSwitcher() {
  const { hasPermission, tenants, tenantsLoading, tenantsError, reloadTenants, selectedTenant, selectTenant } =
    useAuth();
  const [open, setOpen] = useState(false);
  const [filter, setFilter] = useState('');
  const rootRef = useRef<HTMLDivElement | null>(null);
  useDismiss(rootRef, open, () => setOpen(false));

  if (!hasPermission('tenants:impersonate')) return null;

  const customers = tenants.filter((t) => !t.isSystem).sort((a, b) => a.name.localeCompare(b.name));
  const needle = filter.trim().toLowerCase();
  const visible = needle
    ? customers.filter((t) => t.name.toLowerCase().includes(needle) || t.slug.toLowerCase().includes(needle))
    : customers;

  function choose(tenant: { id: string; name: string } | null) {
    setOpen(false);
    setFilter('');
    selectTenant(tenant);
  }

  const itemClass = 'w-full flex items-center gap-2 px-3 py-2 rounded-lg text-xs text-left hover:bg-slate-800 transition';

  return (
    <div ref={rootRef} className="relative">
      <button
        type="button"
        onClick={() => setOpen((prev) => !prev)}
        aria-expanded={open}
        title={selectedTenant ? `Working inside ${selectedTenant.name}` : 'Working on the platform (global)'}
        className={`flex items-center gap-1.5 px-3 py-1.5 rounded-lg text-xs border transition ${
          selectedTenant
            ? 'bg-amber-500/10 border-amber-500/30 text-amber-300'
            : 'bg-indigo-500/10 border-indigo-500/30 text-indigo-300'
        }`}
      >
        {selectedTenant ? <Building2 className="w-3.5 h-3.5 shrink-0" /> : <Globe className="w-3.5 h-3.5 shrink-0" />}
        <span className="max-w-32 truncate">{selectedTenant?.name ?? 'Platform'}</span>
        <ChevronDown className="w-3.5 h-3.5 shrink-0" />
      </button>

      {open && (
        <div className="absolute right-0 mt-2 w-64 bg-slate-900 border border-slate-700 rounded-xl shadow-2xl z-40 p-2">
          <button type="button" onClick={() => choose(null)} className={`${itemClass} text-indigo-300`}>
            <Globe className="w-3.5 h-3.5 shrink-0" />
            <span className="flex-1">Platform (global)</span>
            {!selectedTenant && <Check className="w-3.5 h-3.5 shrink-0" />}
          </button>

          <div className="border-t border-slate-800 mt-1 pt-1">
            {customers.length > FILTER_THRESHOLD && (
              <input
                type="text"
                value={filter}
                onChange={(e) => setFilter(e.target.value)}
                placeholder="Filter tenants..."
                aria-label="Filter tenants"
                className="w-full rounded-lg bg-slate-950 border border-slate-800 px-3 py-1.5 my-1 text-xs focus:outline-none focus:border-indigo-500"
              />
            )}

            {tenantsError ? (
              <div className="px-3 py-2 text-xs text-red-200 space-y-2">
                <p>{tenantsError}</p>
                <button
                  type="button"
                  onClick={() => reloadTenants()}
                  className="px-2.5 py-1 bg-slate-800 hover:bg-slate-700 text-slate-200 border border-slate-700 rounded-lg transition"
                >
                  Retry
                </button>
              </div>
            ) : customers.length === 0 ? (
              <p className="px-3 py-2 text-xs text-slate-500">
                {tenantsLoading ? 'Loading tenants…' : 'No tenants yet'}
              </p>
            ) : visible.length === 0 ? (
              <p className="px-3 py-2 text-xs text-slate-500">No matching tenants</p>
            ) : (
              <div className="max-h-72 overflow-y-auto">
                {visible.map((t) => (
                  <button
                    key={t.id}
                    type="button"
                    onClick={() => choose({ id: t.id, name: t.name })}
                    className={`${itemClass} text-slate-300`}
                  >
                    <Building2 className="w-3.5 h-3.5 shrink-0 text-slate-500" />
                    <span className="flex-1 truncate">{t.name}</span>
                    {t.status === 'Suspended' && (
                      <span className="text-[10px] px-2 py-0.5 rounded-full border bg-amber-500/15 text-amber-300 border-amber-500/30">
                        Suspended
                      </span>
                    )}
                    {selectedTenant?.id === t.id && <Check className="w-3.5 h-3.5 shrink-0 text-amber-300" />}
                  </button>
                ))}
              </div>
            )}
          </div>
        </div>
      )}
    </div>
  );
}
