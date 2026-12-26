import type { ReactNode } from 'react';
import { Lock, UsersRound } from 'lucide-react';
import { Link } from 'react-router';
import { useSession } from '../session/SessionProvider';
import { buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';

/** For a workspace without personas: says who can change that. */
export function NoPersonas() {
  const { hasPermission } = useSession();
  let text = 'Ask your workspace manager to add personas.';
  let action: ReactNode;
  if (hasPermission('packages:toggle')) {
    text = 'Turn on a package to add personas to your workspace.';
    action = (
      <Link to="/settings/packages" className={buttonClass()}>
        Go to Packages
      </Link>
    );
  } else if (hasPermission('personas:write')) {
    text = 'Create a persona to start chatting.';
    action = (
      <Link to="/personas" className={buttonClass()}>
        Go to Personas
      </Link>
    );
  }
  return <EmptyState headingLevel={1} icon={<UsersRound />} title="No personas yet" text={text} action={action} />;
}

/** For a user without personas:read. */
export function PersonasForbidden({ title }: { title: string }) {
  return (
    <EmptyState
      headingLevel={1}
      icon={<Lock />}
      title={title}
      text="You do not have access to personas. Ask your workspace manager."
    />
  );
}
