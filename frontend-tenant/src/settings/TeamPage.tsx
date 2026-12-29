import { useState } from 'react';
import { Plus } from 'lucide-react';
import { isAbortError, refreshSession } from '@shared/client';
import { useSession } from '../session/SessionProvider';
import { usePageTitle } from '../shell/usePageTitle';
import { Button } from '../ui/Button';
import { ConfirmDialog } from '../ui/ConfirmDialog';
import { RemoteContent } from '../ui/RemoteContent';
import { useToast } from '../ui/Toast';
import { useIsMounted } from '../ui/useIsMounted';
import { usePending } from '../ui/usePending';
import { reloadShown, useRemote } from '../ui/useRemote';
import { AddUserDialog } from './AddUserDialog';
import { EditUserDialog } from './EditUserDialog';
import { hasCode, mayHaveHappened, teamErrorText } from './errors';
import { ResetPasswordDialog } from './ResetPasswordDialog';
import {
  createUser,
  deactivateUser,
  type NewUser,
  resetPassword,
  saveUser,
  type TeamUser,
  type UserChange,
  USERS,
} from './team';
import { TeamRow } from './TeamRow';

type OpenDialog = { kind: 'add' } | { kind: 'edit' | 'reset' | 'deactivate'; user: TeamUser };

export function TeamPage() {
  usePageTitle('Team');
  const myId = useSession().user!.id;
  const team = useRemote<TeamUser[]>(USERS);
  const { showToast } = useToast();
  const { pending, run } = usePending();
  const [dialog, setDialog] = useState<OpenDialog | null>(null);
  const isMountedRef = useIsMounted();
  const closeDialog = () => setDialog(null);
  /** The person as the list has them now, not as they were when the dialog was opened. */
  const openedFor = dialog && 'user' in dialog ? dialog.user : null;
  const dialogUser = team.data?.find((user) => user.id === openedFor?.id) ?? openedFor;

  /** The person after the change; null if they are no longer in the team, which this tells the manager itself. */
  async function change(user: TeamUser, request: Promise<TeamUser>): Promise<TeamUser | null> {
    try {
      const saved = await request;
      team.update((list) => list.map((u) => (u.id === saved.id ? saved : u)));
      return saved;
    } catch (err) {
      const isGone = hasCode(err, 'user_not_found');
      if (isGone || mayHaveHappened(err) || hasCode(err, 'last_manager') || hasCode(err, 'conflict')) reloadShown();
      if (!isGone) throw err;
      closeDialog();
      showToast({ kind: 'error', text: `${user.displayName} is no longer in your team.` });
      return null;
    }
  }

  /** The page was left with the Back button before the password could be shown. */
  function reportUnseenPassword(name: string) {
    if (isMountedRef.current) return;
    showToast({ kind: 'error', text: `The new password for ${name} could not be shown. Reset it to get another one.` });
  }

  async function add(newUser: NewUser) {
    try {
      const added = await createUser(newUser);
      team.update((list) => [added, ...list]);
      reportUnseenPassword(added.displayName);
    } catch (err) {
      if (mayHaveHappened(err)) reloadShown();
      throw err;
    }
  }

  async function edit(user: TeamUser, changes: UserChange) {
    if (!(await change(user, saveUser(user.id, changes)))) return;
    showToast({ kind: 'success', text: 'Changes saved.' });
    // Brings the new name into the account menu.
    if (user.id === myId) void refreshSession();
  }

  async function deactivate(user: TeamUser) {
    const request = deactivateUser(user.id).then(() => ({ ...user, isActive: false }));
    if (await change(user, request)) {
      showToast({ kind: 'success', text: `${user.displayName} was deactivated.` });
    }
  }

  async function reactivate(user: TeamUser) {
    try {
      if (await change(user, saveUser(user.id, { isActive: true }))) {
        showToast({ kind: 'success', text: `${user.displayName} was reactivated.` });
      }
    } catch (err) {
      if (isAbortError(err)) return;
      showToast({ kind: 'error', text: `Could not reactivate ${user.displayName}. ${teamErrorText(err)}` });
    }
  }

  async function reset(user: TeamUser, password: string) {
    if (await change(user, resetPassword(user.id, password))) reportUnseenPassword(user.displayName);
  }

  return (
    <div className="mx-auto max-w-4xl px-4 py-8 md:px-8">
      <div className="mb-6 flex flex-wrap items-start justify-between gap-x-6 gap-y-4">
        <div className="min-w-0 flex-1 basis-72">
          <h1 className="text-xl font-semibold tracking-tight">Team</h1>
          <p className="mt-1 text-text-muted">
            Managers can edit personas, packages and the team. Users can chat and ask questions.
          </p>
        </div>
        <Button variant="primary" icon={<Plus />} onClick={() => setDialog({ kind: 'add' })}>
          Add user
        </Button>
      </div>
      <RemoteContent remote={team} loadingLabel="Loading team…">
        {(users) => (
          <ul aria-label="Team" className="divide-y rounded-lg border bg-surface shadow-card">
            {users.map((user) => (
              <TeamRow
                key={user.id}
                user={user}
                isMe={user.id === myId}
                busy={pending.has(user.id)}
                onOpen={(kind) => setDialog({ kind, user })}
                onReactivate={() => void run(user.id, () => reactivate(user))}
              />
            ))}
          </ul>
        )}
      </RemoteContent>

      {dialog?.kind === 'add' && <AddUserDialog onAdd={add} onClose={closeDialog} />}
      {dialogUser && dialog?.kind === 'edit' && (
        <EditUserDialog
          user={dialogUser}
          isMe={dialogUser.id === myId}
          onSave={(changes) => edit(dialogUser, changes)}
          onClose={closeDialog}
        />
      )}
      {dialogUser && dialog?.kind === 'reset' && (
        <ResetPasswordDialog
          user={dialogUser}
          onReset={(password) => reset(dialogUser, password)}
          onClose={closeDialog}
        />
      )}
      {dialogUser && dialog?.kind === 'deactivate' && (
        <ConfirmDialog
          title={`Deactivate ${dialogUser.displayName}?`}
          confirmLabel="Deactivate"
          onConfirm={() => deactivate(dialogUser)}
          onClose={closeDialog}
          errorText={teamErrorText}
        >
          They are signed out and can no longer sign in. Their chats are kept, and you can reactivate them later.
        </ConfirmDialog>
      )}
    </div>
  );
}
