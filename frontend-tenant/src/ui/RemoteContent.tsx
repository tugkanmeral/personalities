import { type ReactNode, useEffect, useRef } from 'react';
import { Banner } from './Banner';
import { Spinner } from './Spinner';
import { TryAgainButton } from './TryAgainButton';
import type { Remote } from './useRemote';

interface RemoteContentProps<T> {
  remote: Remote<T>;
  loadingLabel: string;
  children: (data: T) => ReactNode;
}

/** Shows what useRemote has loaded, with its loading and error states. */
export function RemoteContent<T>({ remote, loadingLabel, children }: RemoteContentProps<T>) {
  const { data, loading, error, reload } = remote;

  // The row with the focus may be missing in the new data.
  const previousDataRef = useRef(data);
  useEffect(() => {
    const isChange = previousDataRef.current !== null && previousDataRef.current !== data;
    previousDataRef.current = data;
    if (isChange && document.activeElement === document.body) document.querySelector('main')?.focus();
  }, [data]);

  return (
    <div className="space-y-4">
      {error && (
        <Banner tone="danger" action={<TryAgainButton onClick={reload} />}>
          {error}
        </Banner>
      )}
      {data !== null ? (
        // The delay keeps quick loads from flickering.
        <div aria-busy={loading} className={`transition-opacity ${loading ? 'opacity-60 delay-200' : ''}`}>
          {children(data)}
        </div>
      ) : (
        loading && <Spinner label={loadingLabel} />
      )}
    </div>
  );
}
