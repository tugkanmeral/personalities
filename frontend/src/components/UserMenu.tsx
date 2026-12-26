import { useRef, useState } from 'react';
import { KeyRound, LogOut } from 'lucide-react';
import { UserRole } from '@shared/types';
import { useAuth } from '../auth/AuthContext';
import { ChangePasswordModal } from '../auth/ChangePasswordModal';
import { useDismiss } from './ui';

const ROLE_LABELS: Record<UserRole, string> = {
  god: 'Platform Admin',
  manager: 'Manager',
  user: 'User',
};

function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  const letters = words.length > 1 ? [words[0], words[words.length - 1]] : words;
  return letters.map((w) => Array.from(w)[0].toUpperCase()).join('') || '?';
}

export function UserMenu() {
  const { user, logout } = useAuth();
  const [open, setOpen] = useState(false);
  const [changingPassword, setChangingPassword] = useState(false);
  const rootRef = useRef<HTMLDivElement | null>(null);
  useDismiss(rootRef, open, () => setOpen(false));

  if (!user) return null;

  const itemClass =
    'w-full flex items-center gap-2 px-3 py-2 rounded-lg text-xs text-slate-300 hover:bg-slate-800 hover:text-white transition';

  return (
    <div ref={rootRef} className="relative">
      <button
        type="button"
        onClick={() => setOpen((prev) => !prev)}
        aria-expanded={open}
        aria-label="Account menu"
        title={user.displayName || user.email}
        className="w-9 h-9 rounded-lg bg-indigo-600/30 hover:bg-indigo-600/50 border border-indigo-500/40 text-indigo-200 text-xs font-bold transition"
      >
        {initialsOf(user.displayName || user.email)}
      </button>

      {open && (
        <div className="absolute right-0 mt-2 w-64 bg-slate-900 border border-slate-700 rounded-xl shadow-2xl z-40 p-2">
          <div className="px-3 py-2 border-b border-slate-800 mb-1 space-y-1">
            <p className="text-sm font-semibold text-slate-100 truncate">{user.displayName}</p>
            <p className="text-xs text-slate-400 truncate">{user.email}</p>
            <div className="flex items-center gap-2 pt-1">
              <span className="text-[10px] px-2 py-0.5 rounded-full font-medium bg-indigo-500/20 text-indigo-300 border border-indigo-500/30 shrink-0">
                {ROLE_LABELS[user.role] ?? user.role}
              </span>
              {user.tenantName && <span className="text-[11px] text-slate-400 truncate">{user.tenantName}</span>}
            </div>
          </div>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              setChangingPassword(true);
            }}
            className={itemClass}
          >
            <KeyRound className="w-3.5 h-3.5" />
            Change password
          </button>
          <button type="button" onClick={() => logout()} className={itemClass}>
            <LogOut className="w-3.5 h-3.5" />
            Sign out
          </button>
        </div>
      )}

      {changingPassword && <ChangePasswordModal onClose={() => setChangingPassword(false)} />}
    </div>
  );
}
