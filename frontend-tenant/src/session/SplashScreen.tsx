import { RotateCw } from 'lucide-react';
import { Button } from '../ui/Button';
import { LogoTile } from '../ui/Logo';
import { Spinner } from '../ui/Spinner';
import { useSession } from './SessionProvider';

/** Covers the app until it is known whether a session exists, so the sign-in form never flashes. */
export function SplashScreen() {
  const { status, retry } = useSession();
  return (
    <main className="flex min-h-dvh flex-col items-center justify-center gap-5 p-4 text-center">
      <LogoTile size="lg" />
      {status === 'unavailable' ? (
        <>
          <p role="alert">Cannot reach the PersonaLab server.</p>
          <Button icon={<RotateCw />} onClick={retry}>
            Retry
          </Button>
        </>
      ) : (
        <Spinner label="Restoring your session…" />
      )}
    </main>
  );
}
