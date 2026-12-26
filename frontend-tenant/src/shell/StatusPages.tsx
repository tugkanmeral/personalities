import type { ReactNode } from 'react';
import { Compass, Inbox, Lock, RotateCw, TriangleAlert } from 'lucide-react';
import { Link } from 'react-router';
import { Button, buttonClass } from '../ui/Button';
import { EmptyState } from '../ui/EmptyState';
import { usePageTitle } from './usePageTitle';

function Centered({ children }: { children: ReactNode }) {
  return <div className="flex min-h-full items-center justify-center p-6">{children}</div>;
}

const homeLink = (
  <Link to="/" className={buttonClass()}>
    Go to the start page
  </Link>
);

export function NotFoundPage() {
  usePageTitle('Page not found');
  return (
    <Centered>
      <EmptyState
        headingLevel={1}
        icon={<Compass />}
        title="Page not found"
        text="The address may be wrong, or the page may have moved."
        action={homeLink}
      />
    </Centered>
  );
}

export function NoAccessPage() {
  usePageTitle('No access');
  return (
    <Centered>
      <EmptyState headingLevel={1} icon={<Lock />} title="You do not have access to this page." action={homeLink} />
    </Centered>
  );
}

export function NothingAvailablePage() {
  usePageTitle('Nothing available');
  return (
    <Centered>
      <EmptyState
        headingLevel={1}
        icon={<Inbox />}
        title="Nothing is available to you yet."
        text="Ask your workspace manager for access."
      />
    </Centered>
  );
}

/** Stands in until the real page exists. */
export function UnbuiltPage({ title }: { title: string }) {
  usePageTitle(title);
  return (
    <div className="mx-auto max-w-4xl px-4 py-8 md:px-8">
      <h1 className="text-xl font-semibold tracking-tight">{title}</h1>
      <p className="mt-6 rounded-lg border border-dashed border-border-strong px-6 py-16 text-center text-text-muted">
        This page is not built yet.
      </p>
    </div>
  );
}

/** Replaces React Router's default, which would show the error and its stack to customers. */
export function CrashPage() {
  usePageTitle('Something went wrong');
  return (
    <main className="flex min-h-dvh items-center justify-center p-6">
      <EmptyState
        headingLevel={1}
        icon={<TriangleAlert />}
        title="Something went wrong."
        action={
          <Button icon={<RotateCw />} onClick={() => window.location.reload()}>
            Reload
          </Button>
        }
      />
    </main>
  );
}
