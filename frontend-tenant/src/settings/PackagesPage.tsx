import { useState } from 'react';
import { Package as PackageIcon } from 'lucide-react';
import { apiJson, isAbortError } from '@shared/client';
import { plural } from '@shared/text';
import type { TenantPackage } from '@shared/types';
import { usePersonas } from '../personas/PersonasProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { ConfirmDialog } from '../ui/ConfirmDialog';
import { EmptyState } from '../ui/EmptyState';
import { RemoteContent } from '../ui/RemoteContent';
import { Switch } from '../ui/Switch';
import { useToast } from '../ui/Toast';
import { usePending } from '../ui/usePending';
import { reloadShown, useRemote } from '../ui/useRemote';
import { hasCode, mayHaveHappened, packageErrorText } from './errors';

type Package = Pick<TenantPackage, 'key' | 'displayName' | 'description' | 'personaCount' | 'isEnabled'>;

const PACKAGES = '/api/tenant/packages';

export function PackagesPage() {
  usePageTitle('Packages');
  const packages = useRemote<Package[]>(PACKAGES);
  const { store: personaStore } = usePersonas();
  const { showToast } = useToast();
  const { pending, run } = usePending();
  const [switchingOff, setSwitchingOff] = useState<Package | null>(null);

  async function change({ key, displayName }: Package, enabled: boolean) {
    try {
      const saved = await apiJson<Package>(`${PACKAGES}/${encodeURIComponent(key)}`, { method: 'PUT', body: { enabled } });
      packages.update((list) => list.map((p) => (p.key === key ? saved : p)));
      personaStore.reload();
    } catch (err) {
      const isWithdrawn = hasCode(err, 'package_not_found');
      if (isWithdrawn || mayHaveHappened(err)) {
        reloadShown();
        personaStore.reload();
      }
      if (!isWithdrawn) throw err;
      showToast({ kind: 'error', text: `${displayName} is no longer available to your workspace.` });
    }
  }

  async function switchOn(pkg: Package) {
    try {
      await change(pkg, true);
    } catch (err) {
      if (!isAbortError(err)) showToast({ kind: 'error', text: packageErrorText(err, pkg.displayName) });
    }
  }

  return (
    <div className="mx-auto max-w-4xl px-4 py-8 md:px-8">
      <h1 className="text-xl font-semibold tracking-tight">Packages</h1>
      <p className="mt-1 mb-6 text-text-muted">
        Switch a package on to give everyone in your workspace its personas.
      </p>
      <RemoteContent remote={packages} loadingLabel="Loading packages…">
        {(list) =>
          list.length === 0 ? (
            <EmptyState
              icon={<PackageIcon />}
              title="No packages yet"
              text="The platform administrator decides which packages your workspace can use."
            />
          ) : (
            <ul aria-label="Packages" className="divide-y rounded-lg border bg-surface shadow-card">
              {list.map((pkg) => (
                <PackageRow
                  key={pkg.key}
                  pkg={pkg}
                  busy={pending.has(pkg.key)}
                  onToggle={() => {
                    if (pkg.isEnabled) setSwitchingOff(pkg);
                    else void run(pkg.key, () => switchOn(pkg));
                  }}
                />
              ))}
            </ul>
          )
        }
      </RemoteContent>
      {switchingOff && (
        <ConfirmDialog
          title={`Switch off ${switchingOff.displayName}?`}
          confirmLabel="Switch off"
          onConfirm={() => change(switchingOff, false)}
          onClose={() => setSwitchingOff(null)}
          errorText={(err) => packageErrorText(err, switchingOff.displayName)}
        >
          Its personas disappear for everyone in your workspace, unless another package that is on includes them.
          Existing chats with them can still be read, but not continued. You can switch the package on again at any time.
        </ConfirmDialog>
      )}
    </div>
  );
}

function PackageRow({ pkg, busy, onToggle }: { pkg: Package; busy: boolean; onToggle: () => void }) {
  const nameId = `package-${pkg.key}`;
  return (
    <li className="flex items-start gap-4 py-4 pr-3 pl-5">
      <div className="min-w-0 flex-1 py-0.5 text-sm wrap-anywhere">
        <h2 id={nameId} className="text-base font-medium">
          {pkg.displayName}
        </h2>
        {pkg.description && <p className="text-text-muted">{pkg.description}</p>}
        <p className="mt-1.5 text-text-muted">{plural(pkg.personaCount, 'persona')}</p>
      </div>
      <Switch checked={pkg.isEnabled} onToggle={onToggle} labelledBy={nameId} busy={busy} />
    </li>
  );
}
