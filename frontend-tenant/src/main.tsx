import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { RouterProvider } from 'react-router/dom';
import './index.css';
import { router } from './router';
import { SessionProvider } from './session/SessionProvider';

if (import.meta.env.DEV && window.location.hostname === 'localhost') {
  // Cookies ignore ports, so on localhost this app would share the session of the admin app.
  const url = new URL(window.location.href);
  url.hostname = '127.0.0.1';
  window.location.replace(url);
} else {
  createRoot(document.getElementById('root')!).render(
    <StrictMode>
      <SessionProvider>
        <RouterProvider router={router} />
      </SessionProvider>
    </StrictMode>
  );
}
