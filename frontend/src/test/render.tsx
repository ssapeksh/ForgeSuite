import { CssBaseline, ThemeProvider } from '@mui/material';
import { QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { AuthContext, type AuthContextProps } from 'react-oidc-context';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { ApiProvider } from '../api/ApiProvider';
import { createQueryClient } from '../app/queryClient';
import { routes } from '../app/routes';
import { theme } from '../app/theme';

export interface FakeAuth {
  isLoading?: boolean;
  isAuthenticated?: boolean;
  accessToken?: string;
  name?: string;
}

/**
 * A stand-in for react-oidc-context: the real provider would redirect to Keycloak. Only what ForgeSuite uses is
 * filled in; the sign-in/out functions are spies, returned separately so tests can assert on them.
 */
export function fakeAuth({
  isLoading = false,
  isAuthenticated = false,
  accessToken = 'test-token',
  name = 'Alice Requester',
}: FakeAuth = {}) {
  const signinRedirect = vi.fn(() => Promise.resolve());
  const signoutRedirect = vi.fn(() => Promise.resolve());
  const value = {
    isLoading,
    isAuthenticated,
    user: isAuthenticated
      ? { access_token: accessToken, profile: { sub: 'alice', name, email: 'alice@forgesuite.local' } }
      : null,
    error: undefined,
    activeNavigator: undefined,
    signinRedirect,
    signoutRedirect,
  } as unknown as AuthContextProps;
  return { value, signinRedirect, signoutRedirect };
}

/** The real routes and providers, in memory, starting at <paramref name="path"/>. */
export function renderApp(path: string, auth = fakeAuth()) {
  const queryClient = createQueryClient();
  const router = createMemoryRouter(routes, { initialEntries: [path] });

  render(
    <ThemeProvider theme={theme}>
      <CssBaseline />
      <AuthContext value={auth.value}>
        <QueryClientProvider client={queryClient}>
          <ApiProvider>
            <RouterProvider router={router} />
          </ApiProvider>
        </QueryClientProvider>
      </AuthContext>
    </ThemeProvider>,
  );

  return { auth, router, queryClient };
}
