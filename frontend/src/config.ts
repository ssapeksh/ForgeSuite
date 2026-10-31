type Setting = 'VITE_API_BASE_URL' | 'VITE_OIDC_AUTHORITY' | 'VITE_OIDC_CLIENT_ID';

// Settings come from .env.development (or the build's environment). A missing one fails at startup, not at the
// first API call.
function required(name: Setting): string {
  const value: unknown = import.meta.env[name];
  if (typeof value !== 'string' || value === '') {
    throw new Error(`Missing ${name}. Set it in frontend/.env.development (see frontend/README.md).`);
  }
  return value;
}

export const config = {
  apiBaseUrl: required('VITE_API_BASE_URL'),
  oidcAuthority: required('VITE_OIDC_AUTHORITY'),
  oidcClientId: required('VITE_OIDC_CLIENT_ID'),
} as const;
