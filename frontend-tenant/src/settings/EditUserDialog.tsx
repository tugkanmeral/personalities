import { useRef, useState } from 'react';
import { requiredError } from '@shared/validation';
import { FormDialog } from '../ui/FormDialog';
import { Select } from '../ui/Select';
import { TextField } from '../ui/TextField';
import { editUserErrors, mayHaveHappened } from './errors';
import { changedFields, ROLE_OPTIONS, type TeamUser, type UserChange } from './team';

interface EditUserDialogProps {
  /** Follows the list while the dialog is open. */
  user: TeamUser;
  isMe: boolean;
  onSave: (change: UserChange) => Promise<void>;
  onClose: () => void;
}

export function EditUserDialog({ user, isMe, onSave, onClose }: EditUserDialogProps) {
  const [edits, setEdits] = useState<UserChange>({});
  const { displayName, role } = { ...user, ...edits };
  /** An earlier save was not confirmed: it may still take effect, so everything edited is sent, changed or not. */
  const isUnsureRef = useRef(false);

  async function submit() {
    const trimmed = 'displayName' in edits ? { ...edits, displayName: displayName.trim() } : edits;
    const change = isUnsureRef.current ? trimmed : changedFields(user, trimmed);
    try {
      if (Object.keys(change).length > 0) await onSave(change);
    } catch (err) {
      if (mayHaveHappened(err)) isUnsureRef.current = true;
      throw err;
    }
    onClose();
  }

  return (
    <FormDialog
      title="Edit user"
      submitLabel="Save"
      onClose={onClose}
      validate={() => ({ displayName: requiredError(displayName) })}
      onSubmit={submit}
      errorsOf={(err) => editUserErrors(err, role === 'manager' && user.role !== 'manager')}
    >
      {(errors) => (
        <>
          <p className="text-sm text-text-muted wrap-anywhere">{user.email}</p>
          <TextField
            label="Display name"
            autoComplete="off"
            value={displayName}
            onChange={(e) => setEdits({ ...edits, displayName: e.target.value })}
            error={errors.displayName}
          />
          <Select
            label="Role"
            options={ROLE_OPTIONS}
            value={role}
            onChange={(e) => setEdits({ ...edits, role: e.target.value as TeamUser['role'] })}
            disabled={isMe}
            hint={isMe ? 'You cannot change your own role or access.' : 'Changing the role signs them out.'}
          />
        </>
      )}
    </FormDialog>
  );
}
