import { Outlet } from 'react-router';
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
      <Outlet />
    </ToastProvider>
  );
}
