import type { ReactNode } from 'react';
import { Lock, UsersRound } from 'lucide-react';
import { Link } from 'react-router';
import { useSession } from '../session/SessionProvider';
import { buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { Spinner } from '../ui/Spinner';
import { TryAgainButton } from '../ui/TryAgainButton';
import { usePersonas } from './PersonasProvider';

interface PersonasUnavailableProps {
  /** For a user without personas:read. */
  forbiddenTitle: string;
}

/** Fills a page that needs personas while there are none to show. */
export function PersonasUnavailable({ forbiddenTitle }: PersonasUnavailableProps) {
  const { state, store } = usePersonas();
  let content = (
    <span className="text-text-muted">
      <Spinner size="md" />
    </span>
  );
  if (state.status === 'ready') content = <NoPersonas headingLevel={1} />;
  if (state.status === 'forbidden') {
    content = (
      <EmptyState
        headingLevel={1}
        icon={<Lock />}
        title={forbiddenTitle}
        text="You do not have access to personas. Ask your workspace manager."
      />
    );
  }
  if (state.status === 'error') {
    content = (
      <EmptyState
        headingLevel={1}
        title="Could not load the personas."
        text={state.error}
        action={<TryAgainButton onClick={() => store.reload()} />}
      />
    );
  }
  return <div className="flex min-h-full items-center justify-center p-6">{content}</div>;
}

interface NoPersonasProps {
  headingLevel: 1 | 2;
  /** On the persona page itself, a link to it would lead nowhere. */
  onPersonasPage?: boolean;
}

/** For a workspace without personas: says who can change that. */
export function NoPersonas({ headingLevel, onPersonasPage }: NoPersonasProps) {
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
    text = onPersonasPage ? 'Create your first persona.' : 'Create a persona to start chatting.';
    action = (
      <Link to={onPersonasPage ? '/personas/new' : '/personas'} className={buttonClass()}>
        {onPersonasPage ? 'New persona' : 'Go to Personas'}
      </Link>
    );
  }
  return (
    <EmptyState headingLevel={headingLevel} icon={<UsersRound />} title="No personas yet" text={text} action={action} />
  );
}
