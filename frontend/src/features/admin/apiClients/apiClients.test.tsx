import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../../../api/client';
import { admin, devGateHandlers, issuedSecret, makeClient, makeKey, makeUsage } from '../../../test/apiClients';
import { fakeAuth, renderApp } from '../../../test/render';
import { api, makeMe, server } from '../../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// Lazy route with the data grid: import it once up front so findBy measures the page, not the import (ISSUE-039).
beforeAll(async () => {
  await import('./index');
});

function fakeDevGate(clients = [makeClient()], keys: Schemas['ApiKeyDto'][] = [makeKey()]) {
  const state = { clients, keys };
  const { handlers, sent } = devGateHandlers(state);
  server.use(...handlers);
  return { state, sent };
}

describe('who can see it', () => {
  it('a non-admin gets "no access" and no Admin menu', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));

    renderApp('/admin/api-clients', signedIn());

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Admin/ })).toBeNull();
  });
});

describe('the list', () => {
  it('shows each client with its owner, plan and scopes, and a row opens its page', async () => {
    fakeDevGate([
      makeClient(),
      makeClient({ id: 'c2', name: 'Reporting tool', scopes: [], isActive: false, planCode: 'STANDARD' }),
    ]);
    const { router } = renderApp('/admin/api-clients', signedIn());

    const grid = await screen.findByRole('grid', { name: 'API clients' });
    const reporting = await within(grid).findByText('Reporting tool');
    expect(within(grid).getByText('Deactivated')).toBeInTheDocument();
    expect(within(grid).getByText('none')).toBeInTheDocument(); // no scopes

    await userEvent.click(reporting);

    expect(await screen.findByRole('heading', { name: 'Reporting tool' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin/api-clients/c2');
    await expectNoAxeViolations();
  });

  it('registers a client with me as the default owner, then opens it', async () => {
    const { sent } = fakeDevGate([]);
    const { router } = renderApp('/admin/api-clients', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Register client' }));
    const dialog = await screen.findByRole('dialog', { name: 'Register an API client' });
    await user.type(await within(dialog).findByRole('textbox', { name: 'Name' }), 'Partner shop');
    await user.type(within(dialog).getByRole('textbox', { name: 'Contact email' }), 'not-an-email');
    await user.click(within(dialog).getByRole('button', { name: 'Register' }));
    expect(await within(dialog).findByText('Give an email address.')).toBeInTheDocument(); // checked before sending
    expect(sent).toHaveLength(0);

    await user.clear(within(dialog).getByRole('textbox', { name: 'Contact email' }));
    await user.type(within(dialog).getByRole('textbox', { name: 'Contact email' }), 'dev@partner.example');
    expect(within(dialog).getByRole('combobox', { name: 'Owner' })).toHaveValue('Ada Admin (ada@forgesuite.local)');
    await user.click(within(dialog).getByRole('button', { name: 'Register' }));

    expect(await screen.findByRole('heading', { name: 'Partner shop' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin/api-clients/c-new');
    expect(await screen.findByText(/was registered\. Next: grant scopes and issue a key\./)).toBeInTheDocument();
    expect(sent[0]?.body).toEqual({
      name: 'Partner shop',
      description: null,
      contactEmail: 'dev@partner.example',
      ownerUserId: admin.id,
      planId: null,
    });
  });
});

describe('overview', () => {
  it('saves exactly the ticked scopes, with the version it was showing', async () => {
    const { sent } = fakeDevGate();
    renderApp('/admin/api-clients/c1', signedIn());
    const user = userEvent.setup();

    const scopes = await screen.findByRole('group', { name: 'Scopes' });
    expect(within(scopes).getByRole('checkbox', { name: /stock\.read/ })).toBeChecked();
    expect(within(scopes).getByRole('checkbox', { name: /legacy\.export/ })).toBeDisabled(); // retired, not held
    await user.click(within(scopes).getByRole('checkbox', { name: /usage\.read/ }));
    await user.click(screen.getByRole('button', { name: 'Save scopes' }));

    expect(await screen.findByText('Scopes saved: stock.read, usage.read.')).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ method: 'PUT', ifMatch: '"5"', body: { scopes: ['stock.read', 'usage.read'] } });
    expect(screen.getByRole('button', { name: 'Save scopes' })).toBeDisabled(); // nothing left to save
    await expectNoAxeViolations();
  });

  it('a stale edit says someone else changed it, and shows the current client', async () => {
    const { state } = fakeDevGate();
    renderApp('/admin/api-clients/c1', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Edit details' }));
    const dialog = await screen.findByRole('dialog', { name: 'Edit Partner shop' });
    state.clients = [makeClient({ name: 'Partner shop (renamed)', eTag: '"6"' })]; // another admin, meanwhile
    await user.type(await within(dialog).findByRole('textbox', { name: /Description/ }), ' and app');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText(/Someone else changed this client while you were editing/)).toBeInTheDocument();
    expect(await screen.findByRole('heading', { name: 'Partner shop (renamed)' })).toBeInTheDocument();
  });

  it('changing the plan says what the new limit will be', async () => {
    const { sent } = fakeDevGate();
    renderApp('/admin/api-clients/c1', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Change plan' }));
    const dialog = await screen.findByRole('dialog', { name: "Change Partner shop's plan" });
    await user.click(await within(dialog).findByRole('combobox', { name: 'Plan' }));
    await user.click(await screen.findByRole('option', { name: 'Enterprise' }));

    expect(
      within(dialog).getByText(
        /3,000 per minute \(TokenBucket\), unlimited\. Applies from the client's next request\./,
      ),
    ).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Change plan' }));

    expect(await screen.findByText('Partner shop is now on Enterprise.')).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ method: 'PUT', ifMatch: '"5"', body: { planId: 3 } });
  });

  it('deactivating asks first and says the keys stop', async () => {
    const { sent } = fakeDevGate();
    renderApp('/admin/api-clients/c1', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Deactivate' }));
    const dialog = await screen.findByRole('dialog', { name: 'Deactivate Partner shop?' });
    expect(within(dialog).getByText(/All of its keys stop working at once/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await screen.findByText(/was deactivated: its keys stopped working\./)).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ method: 'POST', path: '/api/clients/c1/deactivate', ifMatch: '"5"' });
    expect(await screen.findByRole('button', { name: 'Reactivate' })).toBeInTheDocument();
  });
});

describe('keys: the secret is shown once', () => {
  it('shows the new key once, can copy it, and can only be closed once stored; then it is gone everywhere', async () => {
    fakeDevGate();
    const { queryClient } = renderApp('/admin/api-clients/c1?tab=keys', signedIn());
    const user = userEvent.setup(); // also gives navigator.clipboard a fake, readable clipboard

    await user.click(await screen.findByRole('button', { name: 'Issue key' }));
    const form = await screen.findByRole('dialog', { name: 'Issue a key for Partner shop' });
    await user.click(within(form).getByRole('button', { name: 'Issue key' }));

    const shown = await screen.findByRole('dialog', { name: 'Your new API key' });
    expect(within(shown).getByRole('textbox', { name: 'API key' })).toHaveValue(issuedSecret);
    expect(within(shown).getByText('This is the only time the key is shown.')).toBeInTheDocument();

    await user.click(within(shown).getByRole('button', { name: 'Copy' }));
    expect(await within(shown).findByText('Copied to the clipboard.')).toBeInTheDocument();
    // Inside waitFor, not a bare await: a dialog transition finishing meanwhile would be an update outside act.
    await waitFor(async () => {
      expect(await navigator.clipboard.readText()).toBe(issuedSecret);
    });

    const close = within(shown).getByRole('button', { name: 'Close' });
    expect(close).toBeDisabled();
    await user.keyboard('{Escape}');
    expect(screen.getByRole('dialog', { name: 'Your new API key' })).toBeInTheDocument(); // Escape doesn't lose it

    await user.click(within(shown).getByRole('checkbox', { name: 'I have stored this key somewhere safe' }));
    await user.click(close);
    // Gone, not just hidden: wait for the closing transition too (its last update would otherwise land outside act).
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    expect(await screen.findByText(/Key fsk_NewKey000001_…ABCD issued for Partner shop\./)).toBeInTheDocument();
    expect(await screen.findByText('fsk_NewKey000001_…ABCD')).toBeInTheDocument(); // the list shows it by id and hint
    expect(document.body.innerHTML).not.toContain(issuedSecret);
    await waitFor(() => {
      const cached = JSON.stringify([
        queryClient
          .getQueryCache()
          .getAll()
          .map((q) => q.state.data),
        queryClient
          .getMutationCache()
          .getAll()
          .map((m) => m.state),
      ]);
      expect(cached).not.toContain(issuedSecret);
    });
  });

  it('rotates with a grace period and shows the replacement once', async () => {
    const { sent } = fakeDevGate();
    renderApp('/admin/api-clients/c1?tab=keys', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Rotate fsk_AbCdEfGh1234_…wxyz' }));
    const form = await screen.findByRole('dialog', { name: 'Rotate fsk_AbCdEfGh1234_…wxyz' });
    const grace = within(form).getByRole('textbox', { name: 'Grace period (hours)' });
    await user.clear(grace);
    await user.type(grace, '200');
    await user.click(within(form).getByRole('button', { name: 'Rotate' }));
    expect(await within(form).findByText('From 1 to 168 hours (7 days).')).toBeInTheDocument();
    await user.clear(grace);
    await user.type(grace, '48');
    await user.click(within(form).getByRole('button', { name: 'Rotate' }));

    const shown = await screen.findByRole('dialog', { name: 'Your new API key' });
    expect(within(shown).getByRole('textbox', { name: 'API key' })).toHaveValue(issuedSecret);
    expect(sent[0]).toMatchObject({
      path: '/api/clients/c1/keys/AbCdEfGh1234/rotate',
      body: { graceHours: 48, expiresAtUtc: null },
    });
    await user.click(within(shown).getByRole('checkbox', { name: /I have stored this key/ }));
    await user.click(within(shown).getByRole('button', { name: 'Close' }));
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });

    const keys = await screen.findByRole('table', { name: 'Keys' });
    expect(await within(keys).findByText('Retiring')).toBeInTheDocument();
    expect(within(keys).getByText('Replaced by fsk_Rotated00001')).toBeInTheDocument();
  });

  it('revokes with a reason after saying it stops at once', async () => {
    const { sent } = fakeDevGate();
    renderApp('/admin/api-clients/c1?tab=keys', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Revoke fsk_AbCdEfGh1234_…wxyz' }));
    const dialog = await screen.findByRole('dialog', { name: 'Revoke fsk_AbCdEfGh1234_…wxyz?' });
    expect(within(dialog).getByText(/stops working at once/)).toBeInTheDocument();
    await user.type(within(dialog).getByRole('textbox', { name: 'Reason (optional)' }), 'Leaked in a build log');
    await user.click(within(dialog).getByRole('button', { name: 'Revoke' }));

    expect(await screen.findByText('fsk_AbCdEfGh1234_…wxyz was revoked.')).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ body: { reason: 'Leaked in a build log' } });
    expect(await screen.findByText('Revoked: Leaked in a build log')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Revoke fsk_AbCdEfGh1234_…wxyz' })).toBeNull();
    await expectNoAxeViolations();
  });

  it('a deactivated client gets no Issue key button', async () => {
    fakeDevGate([makeClient({ isActive: false })]);
    renderApp('/admin/api-clients/c1?tab=keys', signedIn());

    expect(await screen.findByRole('button', { name: 'Issue key' })).toBeDisabled();
  });
});

describe('usage and audit', () => {
  it('shows the month against the quota, the days newest first, and the busiest routes', async () => {
    fakeDevGate();
    let asked: URLSearchParams | undefined;
    server.use(
      http.get(api('/api/clients/:id/usage'), ({ request }) => {
        asked = new URL(request.url).searchParams;
        return HttpResponse.json(makeUsage());
      }),
    );
    renderApp('/admin/api-clients/c1?tab=usage', signedIn());

    expect(await screen.findByText('8,500 of 10,000 units (85 %).')).toBeInTheDocument();
    expect(screen.getByRole('progressbar', { name: 'Share of the monthly quota used' })).toHaveAttribute(
      'aria-valuenow',
      '85',
    );
    const days = within(screen.getByRole('table', { name: 'Usage by day' }))
      .getAllByRole('row')
      .slice(1)
      .map((row) => within(row).getAllByRole('cell')[0]?.textContent);
    expect(days).toEqual(['2026-11-10', '2026-11-09', '2026-11-08']);
    expect(
      within(screen.getByRole('table', { name: 'Busiest routes' })).getByText('GET /external/v1/whoami'),
    ).toBeInTheDocument();
    const range = (Date.parse(asked?.get('toUtc') ?? '') - Date.parse(asked?.get('fromUtc') ?? '')) / 86_400_000;
    expect(Math.round(range)).toBe(30); // the default period
    await expectNoAxeViolations();
  });

  it('lists the audit trail with names and readable details', async () => {
    fakeDevGate();
    server.use(
      http.get(api('/api/clients/:id/audit'), () =>
        HttpResponse.json([
          {
            action: 'ScopesChanged',
            entityType: 'ApiClient',
            entityId: 'c1',
            actorId: admin.id,
            details: '{"added":["usage.read"],"removed":[]}',
            correlationId: 'trace-42',
            occurredAtUtc: '2026-11-09T10:00:00Z',
          },
        ] satisfies Schemas['AdminAuditRecordDto'][]),
      ),
    );
    renderApp('/admin/api-clients/c1?tab=audit', signedIn());

    const audit = await screen.findByRole('table', { name: 'Audit trail' });
    const [, row] = within(audit).getAllByRole('row');
    if (!row) throw new Error('The audit trail has no rows.');
    const cells = within(row)
      .getAllByRole('cell')
      .map((c) => c.textContent);
    expect(cells.slice(1)).toEqual(['Scopes changed', 'Ada Admin', 'added: usage.read · removed: none', 'trace-42']);
    await expectNoAxeViolations();
  });
});
