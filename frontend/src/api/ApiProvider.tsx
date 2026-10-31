import { useMemo, type ReactNode } from 'react';
import { useAuth } from 'react-oidc-context';
import { config } from '../config';
import { ApiContext } from './apiContext';
import { createApiClient } from './client';

/**
 * The API client for the pages below. It's rebuilt whenever the access token changes (sign-in, renewal, sign-out),
 * so a request never goes out with an old token.
 */
export function ApiProvider({ children, baseUrl = config.apiBaseUrl }: { children: ReactNode; baseUrl?: string }) {
  const token = useAuth().user?.access_token;
  const client = useMemo(() => createApiClient(baseUrl, () => token), [baseUrl, token]);
  return <ApiContext value={client}>{children}</ApiContext>;
}
