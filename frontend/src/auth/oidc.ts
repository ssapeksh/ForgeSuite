import { WebStorageStateStore } from 'oidc-client-ts';
import type { AuthProviderProps } from 'react-oidc-context';
import { config } from '../config';

/**
 * Authorization Code + PKCE against Keycloak's public client "forgesuite-web" (ADR-011, ADR-014).
 * The SPA holds no secret; PKCE proves the code exchange comes from the browser that started the sign-in.
 */
export const oidcSettings: AuthProviderProps = {
  authority: config.oidcAuthority,
  client_id: config.oidcClientId,
  redirect_uri: `${window.location.origin}/`,
  post_logout_redirect_uri: `${window.location.origin}/`,
  scope: 'openid profile email',
  // Renew shortly before the 5-minute access token expires, with the refresh token (no hidden iframe needed).
  automaticSilentRenew: true,
  // ADR-014: sessionStorage, not localStorage. It survives a reload, is cleared with the tab, and isn't shared
  // with other tabs. XSS could still read it; the defence against that is not having XSS (React escapes output).
  userStore: new WebStorageStateStore({ store: window.sessionStorage }),
};

/** Where the user's Keycloak account console is: change password, set up an authenticator app (OTP). */
export const accountConsoleUrl = `${config.oidcAuthority}/account`;
