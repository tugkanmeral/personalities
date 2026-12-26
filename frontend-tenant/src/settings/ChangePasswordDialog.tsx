import { useState } from 'react';
import { MIN_PASSWORD_LENGTH, passwordError } from '@shared/validation';
import { useSession } from '../session/SessionProvider';
import { FormDialog } from '../ui/FormDialog';
import { TextField } from '../ui/TextField';
import { useToast } from '../ui/Toast';
import { changePasswordErrors } from './errors';

export function ChangePasswordDialog({ onClose }: { onClose: () => void }) {
  const { user, changePassword } = useSession();
  const { showToast } = useToast();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirmation, setConfirmation] = useState('');

  function validate() {
    const isSame = current !== '' && next === current;
    return {
      current: current ? undefined : 'Enter your current password.',
      next: passwordError(next) ?? (isSame ? 'Choose a password that differs from the current one.' : undefined),
      confirmation: confirmation === next ? undefined : 'The passwords do not match.',
    };
  }

  return (
    <FormDialog
      title="Change password"
      submitLabel="Change password"
      onClose={onClose}
      validate={validate}
      onSubmit={async () => {
        await changePassword(current, next);
        showToast({ kind: 'success', text: 'Password changed. Your other devices were signed out.' });
        onClose();
      }}
      errorsOf={changePasswordErrors}
    >
      {(errors) => (
        <>
          {/* Tells password managers whose password this is. */}
          <input hidden readOnly type="text" autoComplete="username" value={user?.email ?? ''} />
          <TextField
            label="Current password"
            type="password"
            autoComplete="current-password"
            value={current}
            onChange={(e) => setCurrent(e.target.value)}
            error={errors.current}
          />
          <TextField
            label="New password"
            type="password"
            autoComplete="new-password"
            hint={`At least ${MIN_PASSWORD_LENGTH} characters.`}
            value={next}
            onChange={(e) => setNext(e.target.value)}
            error={errors.next}
          />
          <TextField
            label="Confirm new password"
            type="password"
            autoComplete="new-password"
            value={confirmation}
            onChange={(e) => setConfirmation(e.target.value)}
            error={errors.confirmation}
          />
          <p className="text-sm text-text-muted">Changing your password signs you out on your other devices.</p>
        </>
      )}
    </FormDialog>
  );
}
