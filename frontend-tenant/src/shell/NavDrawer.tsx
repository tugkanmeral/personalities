import { useEffect } from 'react';
import { useModalDialog } from '../ui/useModalDialog';
import { Sidebar } from './Sidebar';

interface NavDrawerProps {
  onClose: () => void;
  onChangePassword: () => void;
}

/** The sidebar on small screens. */
export function NavDrawer({ onClose, onChangePassword }: NavDrawerProps) {
  const dialogProps = useModalDialog({ onClose });

  // From md on the drawer is hidden, and an invisible modal would block the page.
  useEffect(() => {
    const desktop = window.matchMedia('(min-width: 48rem)');
    desktop.addEventListener('change', onClose);
    return () => desktop.removeEventListener('change', onClose);
  }, [onClose]);

  return (
    <dialog
      {...dialogProps}
      aria-label="Navigation"
      className="h-dvh max-h-none w-72 max-w-[85vw] border-r bg-surface-muted text-text shadow-dialog backdrop:bg-overlay"
    >
      <Sidebar onNavigate={onClose} onChangePassword={onChangePassword} />
    </dialog>
  );
}
