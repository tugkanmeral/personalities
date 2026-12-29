import { useEffect, useRef } from 'react';
import { useBlocker } from 'react-router';
import { Button } from './Button';
import { Dialog } from './Dialog';

/** Asks before a page with unsaved changes is left. Render `dialog` in the page. */
export function useUnsavedGuard(isDirty: boolean, isSaving: boolean) {
  const isOffRef = useRef(false);
  const stayRef = useRef<HTMLButtonElement>(null);

  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) =>
      isDirty &&
      !isOffRef.current &&
      // Signing out must always work.
      !nextLocation.state?.signingOut &&
      currentLocation.pathname !== nextLocation.pathname
  );

  useEffect(() => {
    if (!isDirty) return;
    const askFirst = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener('beforeunload', askFirst);
    return () => window.removeEventListener('beforeunload', askFirst);
  }, [isDirty]);

  const dialog = blocker.state === 'blocked' && (
    <Dialog
      title={isSaving ? 'Leave while saving?' : 'Leave without saving?'}
      onClose={blocker.reset}
      initialFocusRef={stayRef}
      footer={
        <>
          <Button ref={stayRef} onClick={blocker.reset}>
            Stay
          </Button>
          <Button variant="danger" onClick={blocker.proceed}>
            Leave
          </Button>
        </>
      }
    >
      {isSaving
        ? 'Your changes are still being saved. If that fails, they will be lost.'
        : 'Your changes will be lost.'}
    </Dialog>
  );

  return {
    dialog,
    /** Call this before leaving after a save. */
    turnOff: () => {
      isOffRef.current = true;
    },
  };
}
