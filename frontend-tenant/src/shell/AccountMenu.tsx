import { ChevronsUpDown, KeyRound, LogOut } from 'lucide-react';
import { useNavigate } from 'react-router';
import { useSession } from '../session/SessionProvider';
import { Menu } from '../ui/Menu';

function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  const letters = words.length > 1 ? [words[0], words[words.length - 1]] : words;
  return letters.map((w) => Array.from(w)[0].toUpperCase()).join('') || '?';
}

export function AccountMenu({ onChangePassword }: { onChangePassword: () => void }) {
  const { user, signOut } = useSession();
  const navigate = useNavigate();
  if (!user) return null;
  const name = user.displayName || user.email;

  return (
    <Menu
      label="Account"
      placement="top-start"
      header={
        <div className="w-52 text-sm">
          <p className="truncate font-medium">{name}</p>
          <p className="truncate text-text-muted">{user.email}</p>
          <p className="truncate text-text-muted">{user.tenantName}</p>
        </div>
      }
      items={[
        { label: 'Change password', icon: <KeyRound />, onSelect: onChangePassword },
        {
          label: 'Sign out',
          icon: <LogOut />,
          onSelect: () => {
            // The next person must not land on the page this one left. The state tells useUnsavedGuard not to ask.
            navigate('/', { replace: true, state: { signingOut: true } });
            signOut();
          },
        },
      ]}
      trigger={(triggerProps) => (
        <button
          type="button"
          {...triggerProps}
          aria-label="Account menu"
          className="flex w-full items-center gap-3 rounded-md p-2 text-left transition-colors hover:bg-surface-hover aria-expanded:bg-surface-hover"
        >
          <span
            aria-hidden
            className="flex size-8 shrink-0 items-center justify-center rounded-full bg-accent-soft text-xs font-semibold text-accent"
          >
            {initialsOf(name)}
          </span>
          <span className="min-w-0 flex-1">
            <span className="block truncate text-sm font-medium">{name}</span>
            <span className="block truncate text-xs text-text-muted">{user.tenantName}</span>
          </span>
          <ChevronsUpDown aria-hidden className="size-4 shrink-0 text-text-muted" />
        </button>
      )}
    />
  );
}
