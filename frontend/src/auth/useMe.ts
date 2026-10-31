import { useQuery } from '@tanstack/react-query';
import { useAuth } from 'react-oidc-context';
import { unwrap } from '../api/client';
import { useApi } from '../api/apiContext';

export const meQueryKey = ['me'] as const;

/**
 * The signed-in person as ForgeSuite sees them: status, roles, positions. GET /api/users/me is the one endpoint a
 * not-yet-active account may call, so this is how the UI learns "awaiting approval".
 */
export function useMe() {
  const api = useApi();
  const { isAuthenticated } = useAuth();
  return useQuery({
    queryKey: meQueryKey,
    queryFn: () => unwrap(api.GET('/api/users/me')),
    enabled: isAuthenticated,
    staleTime: 60_000,
  });
}
