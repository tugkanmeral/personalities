import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';

// Cookies ignore ports: on localhost this app and the admin app would overwrite each other's session.
const address = { host: '127.0.0.1', port: 3001, strictPort: true };

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@shared': fileURLToPath(new URL('../frontend-shared', import.meta.url)) },
  },
  server: {
    ...address,
    // Never '..': the dev server would then hand out backend/appsettings.json.
    fs: { allow: ['.', '../frontend-shared'] },
    proxy: {
      '/api': {
        target: process.env.VITE_API_PROXY_TARGET ?? 'http://localhost:5022',
        changeOrigin: true,
      },
    },
  },
  preview: address,
  test: { environment: 'node', include: ['src/**/*.test.ts'] },
});
