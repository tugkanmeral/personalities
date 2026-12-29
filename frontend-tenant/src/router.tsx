import type { ReactNode } from 'react';
import { createBrowserRouter, Navigate, type RouteObject } from 'react-router';
import { ArenaPage } from './arena/ArenaPage';
import { ConversationPage } from './chat/ConversationPage';
import { NewChatPage } from './chat/NewChatPage';
import { OverviewPage } from './overview/OverviewPage';
import { PersonaFormPage } from './personas/PersonaFormPage';
import { PersonaProfilePage } from './personas/PersonaProfilePage';
import { PersonasPage } from './personas/PersonasPage';
import { useSession } from './session/SessionProvider';
import { PackagesPage } from './settings/PackagesPage';
import { TeamPage } from './settings/TeamPage';
import { AppShell } from './shell/AppShell';
import { landingPath, type PagePath, PAGES } from './shell/pages';
import { RequirePermission } from './shell/RequirePermission';
import { RootLayout } from './shell/RootLayout';
import { CrashPage, NotFoundPage, NothingAvailablePage } from './shell/StatusPages';

const pageElements: Record<PagePath, ReactNode> = {
  '/chat': <NewChatPage />,
  '/arena': <ArenaPage />,
  '/personas': <PersonasPage />,
  '/overview': <OverviewPage />,
  '/settings/packages': <PackagesPage />,
  '/settings/team': <TeamPage />,
};

const personaFormPage = (
  <RequirePermission permission="personas:read">
    <RequirePermission permission="personas:write">
      <PersonaFormPage />
    </RequirePermission>
  </RequirePermission>
);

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
          { path: '/personas/new', element: personaFormPage },
          { path: '/personas/:personaId/edit', element: personaFormPage },
          {
            path: '/personas/:personaId',
            element: (
              <RequirePermission permission="personas:read">
                <PersonaProfilePage />
              </RequirePermission>
            ),
          },
          { path: '*', element: <NotFoundPage /> },
        ],
      },
    ],
  },
]);
