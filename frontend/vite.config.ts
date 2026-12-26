import { fileURLToPath } from 'node:url';
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@shared': fileURLToPath(new URL('../frontend-shared', import.meta.url)) },
  },
  server: {
    port: 3000,
    // Never '..': the dev server would then hand out backend/appsettings.json.
    fs: { allow: ['.', '../frontend-shared'] },
    proxy: {
      '/api': {
        target: process.env.VITE_API_PROXY_TARGET ?? 'http://localhost:5022',
        changeOrigin: true,
      },
    },
  },
});
