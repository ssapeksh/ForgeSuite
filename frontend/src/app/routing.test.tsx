import { expectNoAxeViolations } from '../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import {
  activeUserHandlers,
  api,
  makeMe,
  makeRequest,
  makeUser,
  notActive,
  page,
  server,
  usersHandler,
} from '../test/server';
import { serveRoleTiles } from '../test/dashboard';
import { fakeAuth, renderApp } from '../test/render';

const signedIn = () => fakeAuth({ isAuthenticated: true });

describe('signed out', () => {
  it('Home offers Sign in and Register, which go to Keycloak', async () => {
    const { auth } = renderApp('/');
    const user = userEvent.setup();

    const hero = within(screen.getByRole('main'));

    await user.click(hero.getByRole('button', { name: 'Sign in' }));
    await user.click(hero.getByRole('button', { name: 'Register' }));

    expect(auth.signinRedirect).toHaveBeenNthCalledWith(1);
    expect(auth.signinRedirect).toHaveBeenNthCalledWith(2, { prompt: 'create' });
    await expectNoAxeViolations();
  });

  it('a protected page sends you to Home', async () => {
    renderApp('/dashboard');

    expect(await screen.findByRole('heading', { level: 1, name: 'ForgeSuite' })).toBeInTheDocument();
  });

  it('waits while the session is still loading, instead of bouncing to Home', () => {
    const { router } = renderApp('/dashboard', fakeAuth({ isLoading: true }));

    expect(screen.getByRole('status')).toHaveTextContent('Signing you in');
    expect(router.state.location.pathname).toBe('/dashboard');
  });
});

describe('signed in', () => {
  it('an Active account goes from Home to the Dashboard: counts, rows and profile', async () => {
    serveRoleTiles(); // an admin also gets the support, stock and usage tiles (features/dashboard tests them)
    server.use(
      ...activeUserHandlers(
        makeMe({ roles: ['Admin', 'Requester'] }),
        page([makeRequest({ title: 'New laptop', status: 'PendingApproval' })], 7),
        page([]),
      ),
      usersHandler({ Pending: [makeUser()] }),
    );
    const { router } = renderApp('/', signedIn());

    expect(await screen.findByRole('heading', { name: 'Welcome, Alice Requester' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/dashboard');
    await waitFor(() => {
      expect(screen.getByTestId('mine-count')).toHaveTextContent('7');
    });
    expect(screen.getByText('New laptop')).toBeInTheDocument();
    expect(screen.getByText('Pending approval')).toBeInTheDocument();
    expect(screen.getByTestId('awaiting-count')).toHaveTextContent('0');
    expect(screen.getByText('Nothing is waiting for you.')).toBeInTheDocument();
    expect(screen.getByText(/Analyst, Finance/)).toBeInTheDocument();
    expect(within(screen.getByRole('main')).getByText('Admin')).toBeInTheDocument(); // the role, in the profile (the top bar has an Admin menu too)
    await waitFor(() => {
      expect(screen.getByTestId('registrations-count')).toHaveTextContent('1'); // Admins see the registrations card
    });
    await expectNoAxeViolations();
  });

  it.each([
    ['Pending', 'Your account is awaiting approval'],
    ['Rejected', 'Your registration was not approved'],
    ['Deactivated', 'Your account is not active'],
  ] as const)('a %s account is kept out of the Dashboard', async (status, heading) => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ status, assignments: [] }))));

    renderApp('/dashboard', signedIn());

    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('an approved account that reloads "awaiting approval" lands on the Dashboard', async () => {
    server.use(...activeUserHandlers());

    const { router } = renderApp('/account/pending', signedIn());

    expect(await screen.findByRole('heading', { name: /Welcome/ })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/dashboard');
  });

  it('"Check again" picks up an approval without signing in again', async () => {
    let status: 'Pending' | 'Active' = 'Pending';
    // MSW uses the first matching handler, so this /me goes before the defaults.
    server.use(
      http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ status }))),
      ...activeUserHandlers(),
    );
    renderApp('/account/pending', signedIn());
    await screen.findByRole('heading', { name: 'Your account is awaiting approval' });

    status = 'Active';
    await userEvent.setup().click(screen.getByRole('button', { name: 'Check again' }));

    expect(await screen.findByRole('heading', { name: /Welcome/ })).toBeInTheDocument();
  });

  it('deactivated while using the app: a 403 user.not_active reloads "me" and re-routes', async () => {
    let meCalls = 0;
    server.use(
      http.get(api('/api/users/me'), () => {
        meCalls += 1;
        return HttpResponse.json(makeMe({ status: meCalls === 1 ? 'Active' : 'Deactivated' }));
      }),
      http.get(api('/api/requests'), () => notActive('Deactivated')),
      http.get(api('/api/requests/awaiting-my-approval'), () => notActive('Deactivated')),
      http.get(api('/api/incidents'), () => notActive('Deactivated')),
    );

    renderApp('/dashboard', signedIn());

    expect(await screen.findByRole('heading', { name: 'Your account is not active' })).toBeInTheDocument();
  });

  it('shows a usable message when the API is down, with a retry', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.error()));

    renderApp('/dashboard', signedIn());

    expect(await screen.findByText(/Can't reach the ForgeSuite API/, {}, { timeout: 5000 })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('Sign out forgets cached data and ends the Keycloak session', async () => {
    server.use(...activeUserHandlers());
    const { auth, queryClient } = renderApp('/dashboard', signedIn());
    const user = userEvent.setup();
    await screen.findByRole('heading', { name: /Welcome/ });

    await user.click(screen.getByRole('button', { name: 'Account menu for Alice Requester' }));
    await user.click(screen.getByRole('menuitem', { name: 'Sign out' }));

    expect(auth.signoutRedirect).toHaveBeenCalledOnce();
    expect(queryClient.getQueryCache().getAll()).toHaveLength(0);
  });
});

it('an unknown address shows Not found', async () => {
  renderApp('/no/such/page');

  expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
  await expectNoAxeViolations();
});
