import { useCallback, useRef, useState } from 'react';

/** Keys with a running request. A second action for the same key is ignored until the first has ended. */
export function usePending() {
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());
  // The state comes one render too late for a double click.
  const runningRef = useRef(new Set<string>());

  const run = useCallback(async (key: string, action: () => Promise<void>) => {
    if (runningRef.current.has(key)) return;
    runningRef.current.add(key);
    setPending(new Set(runningRef.current));
    try {
      await action();
    } finally {
      runningRef.current.delete(key);
      setPending(new Set(runningRef.current));
    }
  }, []);

  return { pending, run };
}
