import { RotateCw } from 'lucide-react';
import { Button } from './Button';

/** For a load error that is replaced by a spinner: the button goes away, so the page takes the focus. */
export function TryAgainButton({ onClick }: { onClick: () => void }) {
  return (
    <Button
      icon={<RotateCw />}
      onClick={() => {
        document.querySelector('main')?.focus();
        onClick();
      }}
    >
      Try again
    </Button>
  );
}
