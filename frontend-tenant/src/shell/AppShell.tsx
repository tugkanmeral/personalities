import { type RefObject, useEffect, useRef, useState } from 'react';
import { Menu as MenuIcon } from 'lucide-react';
import { Outlet, useLocation } from 'react-router';
import { IconButton } from '../ui/IconButton';
import { Wordmark } from '../ui/Logo';
import { NavDrawer } from './NavDrawer';
import { Sidebar } from './Sidebar';

export function AppShell() {
  const [drawerOpen, setDrawerOpen] = useState(false);
  const mainRef = useRef<HTMLElement>(null);
  useFocusOnPageChange(mainRef);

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
        <Sidebar />
      </aside>
      <header className="flex h-14 shrink-0 items-center gap-1 border-b px-2 md:hidden">
        <IconButton label="Open menu" icon={<MenuIcon />} onClick={() => setDrawerOpen(true)} />
        <Wordmark />
      </header>
      {drawerOpen && <NavDrawer onClose={() => setDrawerOpen(false)} />}

      <main id="main" ref={mainRef} tabIndex={-1} className="min-h-0 min-w-0 flex-1 overflow-y-auto">
        <Outlet />
      </main>
    </div>
  );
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
