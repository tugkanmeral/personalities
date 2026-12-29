import { useState } from 'react';
import { passwordError } from '@shared/validation';
import { FormDialog } from '../ui/FormDialog';
import { resetPasswordErrors } from './errors';
import { NewPasswordField } from './NewPasswordField';
import { PasswordHandover } from './PasswordHandover';
import type { TeamUser } from './team';

interface ResetPasswordDialogProps {
  user: TeamUser;
  /** Closes the dialog itself if the person is no longer in the team. */
  onReset: (password: string) => Promise<void>;
  onClose: () => void;
}

export function ResetPasswordDialog({ user, onReset, onClose }: ResetPasswordDialogProps) {
  const [password, setPassword] = useState('');
  const [isReset, setIsReset] = useState(false);

  if (isReset) {
    return (
      <PasswordHandover
        title={`${user.displayName} has a new password`}
        note={user.isActive ? undefined : 'They cannot sign in until you reactivate them.'}
        email={user.email}
        password={password}
        onDone={onClose}
      />
    );
  }
  return (
    <FormDialog
      title="Reset password"
      submitLabel="Reset password"
      onClose={onClose}
      validate={() => ({ password: passwordError(password) })}
      onSubmit={async () => {
        await onReset(password);
        setIsReset(true);
      }}
      errorsOf={resetPasswordErrors}
    >
      {(errors) => (
        <>
          <p className="wrap-anywhere">
            New password for {user.displayName} ({user.email}). They are signed out everywhere.
          </p>
          <NewPasswordField label="New password" value={password} onChange={setPassword} error={errors.password} />
        </>
      )}
    </FormDialog>
  );
}
