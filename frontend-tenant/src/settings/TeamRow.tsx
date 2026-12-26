import { Ellipsis, KeyRound, Pencil, RotateCcw, UserMinus } from 'lucide-react';
import { formatDate } from '@shared/text';
import { Badge } from '../ui/Badge';
import { IconButton } from '../ui/IconButton';
import { Menu } from '../ui/Menu';
import type { TeamUser } from './team';

interface TeamRowProps {
  user: TeamUser;
  isMe: boolean;
  /** A request for this person is running. */
  busy: boolean;
  onOpen: (dialog: 'edit' | 'reset' | 'deactivate') => void;
  onReactivate: () => void;
}

export function TeamRow({ user, isMe, busy, onOpen, onReactivate }: TeamRowProps) {
  const { email, displayName, role, isActive, lastLoginAtUtc } = user;
  const edit = { label: 'Edit', icon: <Pencil />, onSelect: () => onOpen('edit'), disabled: busy };
  const otherActions = [
    { label: 'Reset password', icon: <KeyRound />, onSelect: () => onOpen('reset'), disabled: busy },
    isActive
      ? {
          label: 'Deactivate',
          icon: <UserMinus />,
          onSelect: () => onOpen('deactivate'),
          tone: 'danger' as const,
          disabled: busy,
        }
      : { label: 'Reactivate', icon: <RotateCcw />, onSelect: onReactivate, disabled: busy },
  ];

  return (
    <li className="flex items-center gap-3 py-3 pr-2 pl-4 text-sm md:pl-5">
      <div className="min-w-0 flex-1 md:flex md:items-center md:gap-6">
        <div className="min-w-0 flex-1">
          <p className="flex font-medium">
            <span className="truncate" title={displayName}>
              {displayName}
            </span>
            {isMe && <span className="shrink-0 font-normal text-text-muted">&nbsp;(you)</span>}
          </p>
          <p className="truncate text-text-muted" title={email}>
            {email}
          </p>
        </div>
        <div className="mt-2 flex flex-wrap items-center gap-2 md:mt-0 md:shrink-0">
          {!isActive && <Badge tone="warning">Inactive</Badge>}
          <Badge tone={role === 'manager' ? 'accent' : 'neutral'}>{role === 'manager' ? 'Manager' : 'User'}</Badge>
          <span className="text-text-muted md:w-44 md:text-right">
            {lastLoginAtUtc ? `Last sign-in ${formatDate(lastLoginAtUtc)}` : 'Never signed in'}
          </span>
        </div>
      </div>
      <Menu
        label={`Actions for ${displayName}`}
        items={isMe ? [edit] : [edit, ...otherActions]}
        trigger={(props) => <IconButton {...props} label={`Actions for ${displayName}`} icon={<Ellipsis />} />}
      />
    </li>
  );
}
