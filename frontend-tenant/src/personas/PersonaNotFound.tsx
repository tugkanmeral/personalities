import { UserRoundX } from 'lucide-react';
import { Link } from 'react-router';
import { usePageTitle } from '../shell/usePageTitle';
import { buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';

export function PersonaNotFound() {
  usePageTitle('Persona not found');
  return (
    <div role="alert" className="flex min-h-full items-center justify-center p-6">
      <EmptyState
        headingLevel={1}
        icon={<UserRoundX />}
        title="Persona not found"
        text="It may have been deleted, or its package was turned off."
        action={
          <Link to="/personas" className={buttonClass()}>
            All personas
          </Link>
        }
      />
    </div>
  );
}
