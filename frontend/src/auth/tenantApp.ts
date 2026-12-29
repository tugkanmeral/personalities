/// <reference types="vite/client" />

const configured: string = import.meta.env.VITE_TENANT_APP_URL ?? '';

/** Where tenant accounts sign in; fixed at build time, null when unknown. */
export const tenantAppUrl: string | null = /^https?:\/\//.test(configured)
  ? configured
  : import.meta.env.DEV
    ? 'http://127.0.0.1:3001'
    : null;
