import { useQueryClient } from '@tanstack/react-query';
import { useAuth } from 'react-oidc-context';

/** Ends the Keycloak session too (not just this tab's tokens), then comes back to Home. */
export function useSignOut() {
  const auth = useAuth();
  const queryClient = useQueryClient();
  return () => {
    // Nothing cached for this person may be shown to whoever signs in next on this tab.
    queryClient.clear();
    void auth.signoutRedirect();
  };
}
