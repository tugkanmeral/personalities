import { Outlet } from 'react-router';
import { ArenaProvider } from '../arena/ArenaProvider';
import { ChatProvider } from '../chat/ChatProvider';
import { PersonasProvider } from '../personas/PersonasProvider';
import { useSession } from '../session/SessionProvider';
import { SignInPage } from '../session/SignInPage';
import { SplashScreen } from '../session/SplashScreen';
import { ToastProvider } from '../ui/Toast';

export function RootLayout() {
  const { status, user } = useSession();
  if (status === 'loading' || status === 'unavailable') return <SplashScreen />;
  if (!user) return <SignInPage />;
  // The key drops everything the previous user left behind.
  return (
    <ToastProvider key={user.id}>
      <PersonasProvider>
        <ChatProvider>
          <ArenaProvider>
            <Outlet />
          </ArenaProvider>
        </ChatProvider>
      </PersonasProvider>
    </ToastProvider>
  );
}
