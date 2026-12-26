import { type RefObject, useEffect, useRef } from 'react';

/** For work that ends later: tells whether its page is still shown. */
export function useIsMounted(): RefObject<boolean> {
  const ref = useRef(false);
  useEffect(() => {
    ref.current = true;
    return () => {
      ref.current = false;
    };
  }, []);
  return ref;
}
