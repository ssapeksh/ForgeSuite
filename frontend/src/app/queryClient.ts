import { QueryCache, QueryClient } from '@tanstack/react-query';
import { ApiError, isNotActive } from '../api/problem';
import { meQueryKey } from '../auth/useMe';

/**
 * Server state lives here, not in component state: cached per key, refetched when stale or when the window regains
 * focus. Client errors (4xx) aren't retried, since asking again won't change the answer.
 */
export function createQueryClient(): QueryClient {
  const queryClient: QueryClient = new QueryClient({
    queryCache: new QueryCache({
      // An admin may have deactivated this account since we loaded it: reload "me" and let the gates re-route.
      onError: (error) => {
        if (isNotActive(error)) void queryClient.invalidateQueries({ queryKey: meQueryKey });
      },
    }),
    defaultOptions: {
      queries: {
        retry: (failureCount, error) => !(error instanceof ApiError && error.status < 500) && failureCount < 2,
      },
    },
  });
  return queryClient;
}
