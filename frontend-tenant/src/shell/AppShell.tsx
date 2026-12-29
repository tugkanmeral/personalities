import { type RefObject, type UIEvent, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { Menu as MenuIcon } from 'lucide-react';
import { Outlet, useLocation, useNavigationType } from 'react-router';
import { ChangePasswordDialog } from '../settings/ChangePasswordDialog';
import { IconButton } from '../ui/IconButton';
import { Wordmark } from '../ui/Logo';
import { NavDrawer } from './NavDrawer';
import { Sidebar } from './Sidebar';

export function AppShell() {
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [changingPassword, setChangingPassword] = useState(false);
  const mainRef = useRef<HTMLElement>(null);
  useFocusOnPageChange(mainRef);
  const rememberPosition = useScrollPosition(mainRef);

  function openChangePassword() {
    setDrawerOpen(false);
    setChangingPassword(true);
  }

  return (
    <div className="flex h-dvh flex-col md:flex-row">
      <a
        href="#main"
        onClick={(e) => {
          // Keeps "#main" out of the address.
          e.preventDefault();
          mainRef.current?.focus();
        }}
        className="sr-only focus:not-sr-only focus:fixed focus:top-3 focus:left-3 focus:z-10 focus:rounded-md focus:bg-surface focus:px-4 focus:py-2 focus:text-sm focus:font-medium focus:shadow-popover"
      >
        Skip to content
      </a>

      <aside className="hidden w-65 shrink-0 border-r bg-surface-muted md:block">
        <Sidebar onChangePassword={openChangePassword} />
      </aside>
      <header className="flex h-14 shrink-0 items-center gap-1 border-b px-2 md:hidden">
        <IconButton label="Open menu" icon={<MenuIcon />} onClick={() => setDrawerOpen(true)} />
        <Wordmark />
      </header>
      {drawerOpen && <NavDrawer onClose={() => setDrawerOpen(false)} onChangePassword={openChangePassword} />}
      {changingPassword && <ChangePasswordDialog onClose={() => setChangingPassword(false)} />}

      {/* relative: otherwise hidden (sr-only) elements in a long page would make the document itself scroll. */}
      <main
        id="main"
        ref={mainRef}
        tabIndex={-1}
        onScroll={rememberPosition}
        className="relative min-h-0 min-w-0 flex-1 overflow-y-auto"
      >
        <Outlet />
      </main>
    </div>
  );
}

/** A new page starts at the top; Back and Forward return to where the page was left. Returns the scroll handler. */
function useScrollPosition(mainRef: RefObject<HTMLElement | null>) {
  const { key, pathname } = useLocation();
  const navigationType = useNavigationType();
  const positionsRef = useRef(new Map<string, number>());
  const pathnameRef = useRef(pathname);

  useLayoutEffect(() => {
    const main = mainRef.current!;
    const positions = positionsRef.current;
    // For example a filter that is kept in the address.
    const isSamePage = navigationType === 'REPLACE' && pathnameRef.current === pathname;
    pathnameRef.current = pathname;
    if (isSamePage) positions.set(key, main.scrollTop);
    else main.scrollTop = navigationType === 'POP' ? (positions.get(key) ?? 0) : 0;
  }, [key, pathname, navigationType, mainRef]);

  return (e: UIEvent<HTMLElement>) => positionsRef.current.set(key, e.currentTarget.scrollTop);
}

/** Lets keyboard and screen reader users continue in the new page instead of in the old link. */
function useFocusOnPageChange(mainRef: RefObject<HTMLElement | null>) {
  const { pathname } = useLocation();
  const previousRef = useRef(pathname);

  useEffect(() => {
    const previous = previousRef.current;
    previousRef.current = pathname;
    // "/" only redirects to the landing page, which still belongs to opening the app.
    if (previous === pathname || previous === '/') return;
    const main = mainRef.current;
    if (main && !main.contains(document.activeElement)) main.focus();
  }, [pathname, mainRef]);
}
