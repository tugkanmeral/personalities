import type { ReactNode } from 'react';
import { createBrowserRouter, Navigate, type RouteObject } from 'react-router';
import { ConversationPage } from './chat/ConversationPage';
import { NewChatPage } from './chat/NewChatPage';
import { useSession } from './session/SessionProvider';
import { AppShell } from './shell/AppShell';
import { landingPath, type PagePath, PAGES } from './shell/pages';
import { RequirePermission } from './shell/RequirePermission';
import { RootLayout } from './shell/RootLayout';
import { CrashPage, NotFoundPage, NothingAvailablePage, UnbuiltPage } from './shell/StatusPages';

const pageElements: Record<PagePath, ReactNode> = {
  '/chat': <NewChatPage />,
  '/arena': <UnbuiltPage title="Arena" />,
  '/personas': <UnbuiltPage title="Personas" />,
  '/overview': <UnbuiltPage title="Overview" />,
  '/settings/packages': <UnbuiltPage title="Packages" />,
  '/settings/team': <UnbuiltPage title="Team" />,
};

function LandingRedirect() {
  const { hasPermission } = useSession();
  const path = landingPath(hasPermission);
  return path ? <Navigate to={path} replace /> : <NothingAvailablePage />;
}

const devRoutes: RouteObject[] = import.meta.env.DEV
  ? [
      {
        path: '/dev/components',
        lazy: async () => ({ Component: (await import('./dev/ComponentGallery')).ComponentGallery }),
        hydrateFallbackElement: <></>,
      },
    ]
  : [];

export const router = createBrowserRouter([
  ...devRoutes,
  {
    element: <RootLayout />,
    errorElement: <CrashPage />,
    children: [
      {
        element: <AppShell />,
        children: [
          { index: true, element: <LandingRedirect /> },
          ...PAGES.map(({ path, permission }) => ({
            path,
            element: <RequirePermission permission={permission}>{pageElements[path]}</RequirePermission>,
          })),
          {
            path: '/chat/:chatId',
            element: (
              <RequirePermission permission="chat:use">
                <ConversationPage />
              </RequirePermission>
            ),
          },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]);
