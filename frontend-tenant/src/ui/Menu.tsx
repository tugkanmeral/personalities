import { type KeyboardEvent, type ReactNode, type Ref, useEffect, useId, useLayoutEffect, useRef, useState } from 'react';

interface MenuItem {
  label: string;
  icon?: ReactNode;
  onSelect: () => void;
  tone?: 'danger';
  disabled?: boolean;
}

interface TriggerProps {
  ref: Ref<HTMLButtonElement>;
  'aria-haspopup': 'menu';
  'aria-expanded': boolean;
  'aria-controls'?: string;
  onClick: () => void;
  onKeyDown: (e: KeyboardEvent) => void;
}

type Placement = 'top-start' | 'bottom-start' | 'bottom-end';

interface MenuProps {
  /** Accessible name of the item list. */
  label: string;
  /** Renders the button; spread the props onto it. */
  trigger: (props: TriggerProps) => ReactNode;
  items: MenuItem[];
  /** Plain content above the items. */
  header?: ReactNode;
  placement?: Placement;
}

const GAP = 6;
const EDGE = 8;

/** Places the panel at the trigger, on the other side if only that one has room, and inside the window. */
function position(panel: HTMLElement, trigger: HTMLElement, placement: Placement) {
  const rect = trigger.getBoundingClientRect();
  const { clientWidth, clientHeight } = document.documentElement;
  const maxTop = clientHeight - EDGE - panel.offsetHeight;
  const maxLeft = clientWidth - EDGE - panel.offsetWidth;

  const above = rect.top - GAP - panel.offsetHeight;
  const below = rect.bottom + GAP;
  const preferAbove = placement === 'top-start';
  const useAbove = preferAbove ? above >= EDGE || below > maxTop : below > maxTop && above >= EDGE;
  const left = placement === 'bottom-end' ? rect.right - panel.offsetWidth : rect.left;

  panel.style.top = `${Math.max(EDGE, Math.min(useAbove ? above : below, maxTop))}px`;
  panel.style.left = `${Math.max(EDGE, Math.min(left, maxLeft))}px`;
}

export function Menu({ label, trigger, items, header, placement = 'bottom-end' }: MenuProps) {
  /** Which item gets the focus when the menu opens; null = closed. */
  const [opened, setOpened] = useState<'first' | 'last' | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const menuId = useId();

  const close = () => setOpened(null);
  const enabledItems = () => [...panelRef.current!.querySelectorAll<HTMLElement>('[role="menuitem"]:enabled')];

  useLayoutEffect(() => {
    if (!opened) return;
    const panel = panelRef.current!;
    panel.showPopover();
    position(panel, triggerRef.current!, placement);
    enabledItems().at(opened === 'first' ? 0 : -1)?.focus();
    return () => panel.hidePopover();
  }, [opened, placement]);

  useEffect(() => {
    if (!opened) return;
    const onPointerDown = (e: PointerEvent) => {
      const target = e.target as Node;
      if (!panelRef.current?.contains(target) && !triggerRef.current?.contains(target)) close();
    };
    const onMove = () => {
      // The item with the focus goes away. Focus anywhere else stays.
      if (panelRef.current?.contains(document.activeElement)) triggerRef.current?.focus({ preventScroll: true });
      close();
    };
    const onScroll = (e: Event) => {
      if ((e.target as Node).contains(triggerRef.current)) onMove();
    };
    document.addEventListener('pointerdown', onPointerDown, true);
    document.addEventListener('scroll', onScroll, true);
    window.addEventListener('resize', onMove);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown, true);
      document.removeEventListener('scroll', onScroll, true);
      window.removeEventListener('resize', onMove);
    };
  }, [opened]);

  function handleKeyDown(e: KeyboardEvent) {
    if (!opened) {
      if (e.key !== 'ArrowDown' && e.key !== 'ArrowUp') return;
      e.preventDefault();
      setOpened(e.key === 'ArrowDown' ? 'first' : 'last');
      return;
    }
    if (e.key === 'Tab') {
      // The browser then moves on from the trigger.
      triggerRef.current?.focus();
      close();
      return;
    }

    const enabled = enabledItems();
    const index = enabled.indexOf(document.activeElement as HTMLElement);
    if (e.key === 'ArrowDown') enabled[(index + 1) % enabled.length]?.focus();
    else if (e.key === 'ArrowUp') enabled.at(index <= 0 ? -1 : index - 1)?.focus();
    else if (e.key === 'Home') enabled[0]?.focus();
    else if (e.key === 'End') enabled.at(-1)?.focus();
    else if (e.key === 'Escape') {
      triggerRef.current?.focus();
      close();
    } else return;
    e.preventDefault();
    // A dialog around the menu must not close as well.
    e.stopPropagation();
  }

  return (
    <>
      {trigger({
        ref: triggerRef,
        'aria-haspopup': 'menu',
        'aria-expanded': opened !== null,
        'aria-controls': opened ? menuId : undefined,
        onClick: () => setOpened(opened ? null : 'first'),
        onKeyDown: handleKeyDown,
      })}
      {opened && (
        <div
          ref={panelRef}
          popover="manual"
          onKeyDown={handleKeyDown}
          className="fixed inset-auto m-0 max-h-[calc(100dvh-1rem)] max-w-[calc(100vw-1rem)] min-w-44 overflow-y-auto rounded-md border bg-surface p-1.5 text-text shadow-popover"
        >
          {header && <div className="mb-1.5 border-b px-2.5 pt-1.5 pb-2.5">{header}</div>}
          <div role="menu" id={menuId} aria-label={label}>
            {items.map((item, i) => (
              <button
                // Labels can repeat: two personas may have the same name.
                key={i}
                type="button"
                role="menuitem"
                tabIndex={-1}
                disabled={item.disabled}
                onClick={() => {
                  // Focus first, so that a dialog opened by the item gives it back to the trigger.
                  triggerRef.current?.focus();
                  close();
                  item.onSelect();
                }}
                className={`flex h-11 w-full items-center gap-2.5 rounded-sm px-2.5 text-left text-sm not-disabled:hover:bg-surface-hover focus:bg-surface-hover disabled:cursor-not-allowed disabled:opacity-50 md:h-9 [&_svg]:size-4 ${
                  item.tone === 'danger' ? 'text-danger' : ''
                }`}
              >
                {item.icon && <span aria-hidden>{item.icon}</span>}
                {item.label}
              </button>
            ))}
          </div>
        </div>
      )}
    </>
  );
}
