import { CssBaseline, ThemeProvider } from '@mui/material';
import { QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { AuthProvider } from 'react-oidc-context';
import { createBrowserRouter } from 'react-router';
import { RouterProvider } from 'react-router/dom';
import { ApiProvider } from '../api/ApiProvider';
import { paths } from '../auth/accountRouting';
import { oidcSettings } from '../auth/oidc';
import { createQueryClient } from './queryClient';
import { routes } from './routes';
import { theme } from './theme';

/** Providers, outermost first: look and feel → who you are → server state → the API → the pages. */
export function App() {
  const [queryClient] = useState(createQueryClient);
  const [router] = useState(() => createBrowserRouter(routes));

  return (
    <ThemeProvider theme={theme}>
      <CssBaseline />
      <AuthProvider
        {...oidcSettings}
        // Back from Keycloak with ?code=…&state=…: the tokens are stored, so drop those from the address bar.
        onSigninCallback={() => void router.navigate(paths.dashboard, { replace: true })}
      >
        <QueryClientProvider client={queryClient}>
          <ApiProvider>
            <RouterProvider router={router} />
          </ApiProvider>
        </QueryClientProvider>
      </AuthProvider>
    </ThemeProvider>
  );
}
