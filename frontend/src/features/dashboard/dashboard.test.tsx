import { expectNoAxeViolations } from '../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../../api/client';
import { clientUsage, lowStockItem, paged, serveRoleTiles, usageSummary } from '../../test/dashboard';
import { heidi, makeIncident } from '../../test/incidents';
import { fakeAuth, renderApp } from '../../test/render';
import { activeUserHandlers, api, makeMe, page, problem, server } from '../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true });
const requester = makeMe({ roles: ['Requester'] });
const operator = makeMe({ displayName: 'Grace Operator', roles: ['Requester', 'InventoryOperator'] });
const admin = makeMe({ displayName: 'Ada Admin', roles: ['Admin', 'Requester'] });

const tile = (name: string) => screen.getByRole('region', { name });

/** Answers /api/incidents by its query (my open ones, or the support count) and records each query string. */
function incidentsByQuery(mine: Schemas['IncidentDto'][], openCount = 0) {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(api('/api/incidents'), ({ request }) => {
      const query = new URL(request.url).searchParams;
      calls.push(query);
      return HttpResponse.json(query.has('reportedByMe') ? paged(mine) : paged([], openCount));
    }),
  );
  return calls;
}

/**
 * Every tile's endpoint answers empty; then `setup` adds the test's own handlers, in front of those (a later
 * server.use wins), and the Dashboard opens.
 */
async function showDashboard(me: Schemas['MeDto'], setup?: () => void) {
  serveRoleTiles();
  server.use(...activeUserHandlers(me, page([]), page([])));
  setup?.();
  renderApp('/dashboard', signedIn());
  await screen.findByRole('heading', { name: `Welcome, ${me.displayName}` });
  return userEvent.setup();
}

describe('which tiles each role sees (P6-3)', () => {
  it.each([
    ['a requester', requester, []],
    ['an inventory operator', operator, ['Low stock']],
    ['a support agent', heidi, ['Open incidents']],
    ['an admin', admin, ['Open incidents', 'Low stock', 'Registrations waiting', 'API usage this month']],
  ] as const)('%s', async (_, me, extra) => {
    await showDashboard(me);

    const headings = screen.getAllByRole('heading', { level: 2 }).map((h) => h.textContent);
    expect(headings).toEqual(['Awaiting my approval', 'My requests', 'My open incidents', ...extra, 'Your profile']);
    await expectNoAxeViolations();
  });

  it("the profile lists ForgeSuite's roles only, not Keycloak's internal ones (P7-4)", async () => {
    await showDashboard(
      makeMe({ roles: ['default-roles-forgesuite', 'offline_access', 'Requester', 'uma_authorization', 'Admin'] }),
    );

    const profile = screen.getByRole('region', { name: 'Your profile' });
    expect(within(profile).getByText('Requester')).toBeInTheDocument();
    expect(within(profile).getByText('Admin')).toBeInTheDocument();
    for (const internal of ['default-roles-forgesuite', 'offline_access', 'uma_authorization'])
      expect(within(profile).queryByText(internal)).not.toBeInTheDocument();
  });

  it("a requester's Dashboard sends no query for tiles it doesn't show", async () => {
    // No serveRoleTiles(): a call to the stock, overdue, usage or users endpoint would fail the test (unhandled).
    server.use(...activeUserHandlers(requester, page([]), page([])));
    renderApp('/dashboard', signedIn());

    expect(await screen.findByText('None of your incidents are open.')).toBeInTheDocument();
  });
});

describe('My open incidents', () => {
  it('asks for my open ones only, and lists them with their number, priority, status and overdue flag', async () => {
    let calls: URLSearchParams[] = [];
    await showDashboard(requester, () => {
      calls = incidentsByQuery([
        makeIncident({ id: 'inc-7', number: 'INC-1007', title: 'VPN drops', priority: 'P2High', status: 'InProgress' }),
        makeIncident({ id: 'inc-8', number: 'INC-1008', title: 'Printer jam', priority: 'P4Low', isOverdue: true }),
      ]);
    });

    const list = await within(tile('My open incidents')).findByRole('list', { name: 'My open incidents' });
    expect(within(list).getByRole('link', { name: 'INC-1007 · VPN drops' })).toHaveAttribute(
      'href',
      '/incidents/inc-7',
    );
    expect(within(list).getByText('P2 · In progress')).toBeInTheDocument();
    expect(within(list).getAllByText('Overdue')).toHaveLength(1);
    expect(screen.getByTestId('my-incidents-count')).toHaveTextContent('2');
    expect(calls.map((query) => Object.fromEntries(query))).toContainEqual({
      reportedByMe: 'true',
      open: 'true',
      pageSize: '5',
    });
    expect(within(tile('My open incidents')).getByRole('link', { name: 'See all' })).toHaveAttribute(
      'href',
      '/incidents?view=mine',
    );
  });
});

describe('Open incidents (support)', () => {
  it('counts the open ones, says how many are overdue, and lists the deadline each one missed', async () => {
    const late = makeIncident({ id: 'inc-3', number: 'INC-1003', title: 'Mail is down', isOverdue: true }, 30); // response 15 min late
    const responded = makeIncident(
      {
        id: 'inc-4',
        number: 'INC-1004',
        title: 'Slow ERP',
        isOverdue: true,
        firstRespondedAtUtc: new Date().toISOString(),
      },
      300, // resolution an hour late
    );
    let calls: URLSearchParams[] = [];
    await showDashboard(heidi, () => {
      calls = incidentsByQuery([], 12);
      server.use(http.get(api('/api/incidents/sla/overdue'), () => HttpResponse.json(paged([late, responded], 2))));
    });

    const support = tile('Open incidents');
    await waitFor(() => {
      expect(within(support).getByTestId('open-incidents-count')).toHaveTextContent('12');
    });
    expect(calls.map((query) => Object.fromEntries(query))).toContainEqual({ open: 'true', pageSize: '1' });
    expect(await within(support).findByTestId('overdue-count')).toHaveTextContent('2 overdue');
    const list = within(support).getByRole('list', { name: 'Most overdue' });
    expect(within(list).getByRole('link', { name: 'INC-1003 · Mail is down' })).toHaveAttribute(
      'href',
      '/incidents/inc-3',
    );
    expect(within(list).getByText(/^P1 · Response was due/)).toBeInTheDocument();
    expect(within(list).getByText(/^P1 · Resolution was due/)).toBeInTheDocument();
    expect(within(support).getByRole('link', { name: 'Overdue queue' })).toHaveAttribute('href', '/incidents/overdue');
  });
});

describe('Low stock (operators)', () => {
  it('shows the count and each product against its threshold, and links to Stock', async () => {
    await showDashboard(operator, () => {
      server.use(
        http.get(api('/api/inventory/low-stock'), () =>
          HttpResponse.json(
            paged([lowStockItem(), lowStockItem({ sku: 'TONER-K', name: 'Black toner', quantityAvailable: 0 })], 7),
          ),
        ),
      );
    });

    const stock = tile('Low stock');
    expect(await within(stock).findByText('CAB-USB-C · USB-C cable')).toBeInTheDocument();
    expect(within(stock).getByText('5 EA available · reorder at 20')).toBeInTheDocument();
    expect(within(stock).getByText('0 EA available · reorder at 20')).toBeInTheDocument();
    expect(within(stock).getByTestId('low-stock-count')).toHaveTextContent('7');
    expect(within(stock).getByRole('link', { name: 'Open Stock' })).toHaveAttribute('href', '/inventory/stock');
  });
});

describe('API usage this month (admins, ISSUE-080)', () => {
  it("shows the month's totals and the five clients closest to their quota, in the API's order", async () => {
    const busy = clientUsage({ clientId: 'c-busy', name: 'Busy', units: 8_550, percentUsed: 85.5 });
    const over = clientUsage({ clientId: 'c-over', name: 'Over', units: 10_400, percentUsed: 104 });
    const clients = [
      over,
      busy,
      clientUsage({ name: 'Quiet', units: 10, percentUsed: 0.1, isActive: false }),
      clientUsage({ name: 'Idle' }),
      clientUsage({ name: 'Unlimited', plan: 'ENTERPRISE', units: 50_000, monthlyQuota: null, percentUsed: null }),
      clientUsage({ name: 'Sixth' }),
    ];
    await showDashboard(admin, () => {
      server.use(
        http.get(api('/api/usage'), () =>
          HttpResponse.json(
            usageSummary(clients, { requests: 69_050, units: 68_960, rateLimited: 90, serverErrors: 3 }),
          ),
        ),
      );
    });

    const usage = tile('API usage this month');
    const list = await within(usage).findByRole('list', { name: 'Clients by share of quota' });
    expect(
      within(list)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Over', 'Busy', 'Quiet', 'Idle', 'Unlimited']);
    expect(within(usage).getByTestId('usage-count')).toHaveTextContent(new Intl.NumberFormat().format(68_960));
    expect(within(usage).getByTestId('usage-totals')).toHaveTextContent(/calls · 90 rate-limited · 3 server errors/);
    expect(within(list).getByRole('link', { name: 'Busy' })).toHaveAttribute(
      'href',
      '/admin/api-clients/c-busy?tab=usage',
    );
    expect(within(list).getByRole('progressbar', { name: 'Busy: 85.5 % of the monthly quota' })).toHaveAttribute(
      'aria-valuenow',
      '85.5',
    );
    expect(within(list).getByRole('progressbar', { name: 'Over: 104 % of the monthly quota' })).toHaveAttribute(
      'aria-valuenow',
      '100',
    );
    expect(within(list).getByText(/units \(no quota\)/)).toBeInTheDocument();
    expect(within(list).getAllByRole('progressbar')).toHaveLength(4); // none for the unlimited plan
    expect(within(list).getByText('Inactive')).toBeInTheDocument();
  });

  it('says so when there are no clients', async () => {
    await showDashboard(admin);

    expect(await within(tile('API usage this month')).findByText('No API clients yet.')).toBeInTheDocument();
  });
});

it('one failing tile shows its error and a retry, while the others still load', async () => {
  let fail = true;
  const user = await showDashboard(admin, () => {
    server.use(
      // A 4xx: not retried by the query client, so the error shows at once (5xx is retried twice first).
      http.get(api('/api/inventory/low-stock'), () =>
        fail
          ? problem(403, 'auth.forbidden', 'Stock is unavailable to you')
          : HttpResponse.json(paged([lowStockItem()], 1)),
      ),
    );
  });

  const stock = tile('Low stock');
  const retry = await within(stock).findByRole('button', { name: 'Try again' });
  expect(within(stock).getByTestId('low-stock-count')).toHaveTextContent('–');
  expect(await within(tile('API usage this month')).findByText('No API clients yet.')).toBeInTheDocument();
  expect(within(tile('My open incidents')).getByText('None of your incidents are open.')).toBeInTheDocument();

  fail = false;
  await user.click(retry);

  expect(await within(stock).findByText('CAB-USB-C · USB-C cable')).toBeInTheDocument();
  expect(within(stock).getByTestId('low-stock-count')).toHaveTextContent('1');
  await expectNoAxeViolations();
});
