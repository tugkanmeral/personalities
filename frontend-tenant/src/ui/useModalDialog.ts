import { type KeyboardEvent, type MouseEvent, type RefObject, type SyntheticEvent, useLayoutEffect, useRef } from 'react';

interface ModalDialogOptions {
  onClose: () => void;
  /** Keeps the dialog open, e.g. while its request runs. */
  busy?: boolean;
  initialFocusRef?: RefObject<HTMLElement | null>;
}

/** Props for a native <dialog> that is open for as long as it is mounted. */
export function useModalDialog({ onClose, busy, initialFocusRef }: ModalDialogOptions) {
  const ref = useRef<HTMLDialogElement>(null);

  // A layout effect, because its cleanup still finds the element in the page: only then does close() return the focus.
  useLayoutEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    initialFocusRef?.current?.focus();
    return () => {
      dialog.close();
      // The opener is gone, or hidden since the window was resized.
      const { activeElement } = document;
      if (activeElement === document.body || dialog.contains(activeElement)) document.querySelector('main')?.focus();
    };
  }, [initialFocusRef]);

  // The button that started the work is disabled now; without focus in the dialog, Escape would bypass onKeyDown.
  useLayoutEffect(() => {
    if (busy) ref.current!.focus();
  }, [busy]);

  function requestClose(e: SyntheticEvent) {
    e.preventDefault();
    e.stopPropagation();
    if (!busy) onClose();
  }

  return {
    ref,
    // A click on plain text keeps the focus inside.
    tabIndex: -1,
    // Chrome closes a dialog on the second Escape without asking, so the key itself is handled here.
    onKeyDown: (e: KeyboardEvent) => {
      if (e.key === 'Escape') requestClose(e);
    },
    // The back gesture on Android.
    onCancel: requestClose,
    // mousedown, so that dragging a text selection out of the dialog does not close it.
    onMouseDown: (e: MouseEvent) => {
      if (e.target !== e.currentTarget) return;
      // The browser would move the focus to the page after close() has returned it.
      e.preventDefault();
      if (!busy) onClose();
    },
  };
}
