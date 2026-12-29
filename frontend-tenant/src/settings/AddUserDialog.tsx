import { useState } from 'react';
import { emailError, passwordError, requiredError } from '@shared/validation';
import { FormDialog } from '../ui/FormDialog';
import { Select } from '../ui/Select';
import { TextField } from '../ui/TextField';
import { addUserErrors } from './errors';
import { NewPasswordField } from './NewPasswordField';
import { PasswordHandover } from './PasswordHandover';
import { type NewUser, ROLE_OPTIONS, type TeamUser } from './team';

interface AddUserDialogProps {
  onAdd: (user: NewUser) => Promise<void>;
  onClose: () => void;
}

export function AddUserDialog({ onAdd, onClose }: AddUserDialogProps) {
  const [email, setEmail] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [role, setRole] = useState<TeamUser['role']>('user');
  const [added, setAdded] = useState<NewUser | null>(null);

  async function submit() {
    const user = { email: email.trim(), displayName: displayName.trim(), password, role };
    await onAdd(user);
    setAdded(user);
  }

  if (added) {
    return (
      <PasswordHandover
        title={`${added.displayName} can sign in now`}
        email={added.email}
        password={added.password}
        onDone={onClose}
      />
    );
  }
  return (
    <FormDialog
      title="Add user"
      submitLabel="Add user"
      onClose={onClose}
      validate={() => ({
        email: emailError(email),
        displayName: requiredError(displayName),
        password: passwordError(password),
      })}
      onSubmit={submit}
      errorsOf={(err) => addUserErrors(err, displayName.trim())}
    >
      {(errors) => (
        <>
          <TextField
            label="Email"
            type="email"
            autoComplete="off"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            error={errors.email}
          />
          <TextField
            label="Display name"
            autoComplete="off"
            value={displayName}
            onChange={(e) => setDisplayName(e.target.value)}
            error={errors.displayName}
          />
          <NewPasswordField label="Initial password" value={password} onChange={setPassword} error={errors.password} />
          <Select
            label="Role"
            options={ROLE_OPTIONS}
            value={role}
            onChange={(e) => setRole(e.target.value as TeamUser['role'])}
          />
        </>
      )}
    </FormDialog>
  );
}
