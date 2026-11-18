import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { fakeAuth, renderApp } from '../../../test/render';
import { api, makeMe, problem, server } from '../../../test/server';
import { adaUser, dan, eve, makeAssignment, pat, serveCore, type CoreState } from '../../../test/users';

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// Both pages are one lazy chunk with the data grid: load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});

/** Dan: Head of Finance (primary) and Finance Analyst now, Infra Engineer in the past (ended by the system). */
function danWithPositions(): CoreState {
  return {
    users: [adaUser, dan, eve, pat],
    assignments: [
      makeAssignment({
        id: 112,
        userId: 'u-dan',
        positionId: 12,
        isPrimary: true,
        startsOnUtc: '2026-10-05T09:00:00Z',
      }),
      makeAssignment({
        id: 111,
        userId: 'u-dan',
        positionId: 11,
        startsOnUtc: '2026-10-01T09:00:00Z',
        createdByName: null,
      }),
      makeAssignment({
        id: 121,
        userId: 'u-dan',
        positionId: 21,
        startsOnUtc: '2026-01-01T09:00:00Z',
        endsOnUtc: '2026-09-30T17:00:00Z',
        updatedBy: '00000000-0000-0000-0000-000000000000',
        updatedByName: null,
      }),
    ],
  };
}

const gridNames = (grid: HTMLElement) =>
  within(grid)
    .getAllByRole('row')
    .slice(1)
    .map((row) => within(row).getAllByRole('gridcell')[0]?.textContent);

async function openUser(state: CoreState, id = 'u-dan') {
  const sent = serveCore(state);
  renderApp(`/admin/users/${id}`, signedIn());
  await screen.findByRole('heading', { level: 1 });
  return { sent, user: userEvent.setup() };
}

describe('who can see it', () => {
  it('admins find Users in the Admin menu', async () => {
    serveCore(danWithPositions());
    renderApp('/admin/users', signedIn());
    await screen.findByRole('grid', { name: 'Users' });
    await userEvent.click(screen.getByRole('button', { name: /^Admin, / }));
    expect(screen.getByRole('menuitem', { name: 'Users' })).toHaveAttribute('href', '/admin/users');
  });

  it('a non-admin opening the address gets "no access"', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));

    renderApp('/admin/users', signedIn());

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
  });
});

describe('the list', () => {
  it('shows active accounts with their primary position; Deactivated and All are tabs in the address', async () => {
    serveCore(danWithPositions());
    const { router } = renderApp('/admin/users', signedIn());
    const user = userEvent.setup();

    const grid = await screen.findByRole('grid', { name: 'Users' });
    await within(grid).findByText('Head of Finance, Finance');
    expect(gridNames(grid)).toEqual(['Ada Admin', 'Dan Finance']);
    expect(within(grid).getByText('None')).toBeInTheDocument(); // Ada holds no position

    await user.click(screen.getByRole('tab', { name: 'Deactivated' }));
    expect(router.state.location.search).toBe('?tab=deactivated');
    await waitFor(() => {
      expect(gridNames(screen.getByRole('grid', { name: 'Users' }))).toEqual(['Eve Former']);
    });

    await user.click(screen.getByRole('tab', { name: 'All' }));
    await waitFor(() => {
      expect(gridNames(screen.getByRole('grid', { name: 'Users' }))).toHaveLength(4); // Pending too, only here
    });
    await expectNoAxeViolations();
  });

  it('a row opens the user', async () => {
    serveCore(danWithPositions());
    const { router } = renderApp('/admin/users', signedIn());

    await userEvent.click(await screen.findByText('Dan Finance'));

    expect(await screen.findByRole('heading', { level: 1, name: 'Dan Finance' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin/users/u-dan');
  });
});

describe("a user's page", () => {
  it('lists current positions primary first with who assigned them, and past ones with who ended them', async () => {
    await openUser(danWithPositions());

    const current = await screen.findByRole('list', { name: 'Current positions' });
    const items = within(current).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent('Head of Finance, FinancePrimary');
    expect(items[0]).toHaveTextContent('assigned by Ada Admin');
    expect(items[1]).toHaveTextContent('Finance Analyst, Finance');
    expect(items[1]).toHaveTextContent('assigned by System'); // no name: the system
    const primaryRow = items[0];
    if (!(primaryRow instanceof HTMLElement)) throw new Error('No current position listed');
    expect(within(primaryRow).queryByRole('button', { name: /Make .* primary/ })).toBeNull(); // already primary
    const past = screen.getByRole('list', { name: 'Past positions' });
    expect(past).toHaveTextContent('Infra Engineer, IT');
    expect(past).toHaveTextContent('ended by System');
    expect(screen.getByText('Roles are managed in Keycloak.')).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('a pending registration points to Registrations and offers no actions', async () => {
    await openUser(danWithPositions(), 'u-pat');

    expect(screen.getByRole('link', { name: 'Registrations' })).toHaveAttribute('href', '/admin/registrations');
    expect(screen.queryByRole('button', { name: 'Deactivate' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Assign position' })).toBeNull();
  });

  it("an admin can't deactivate their own account here", async () => {
    await openUser(danWithPositions(), 'u-ada');

    expect(screen.getByText(/This is your account/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Deactivate' })).toBeNull();
  });
});

describe('status', () => {
  it('deactivate needs a reason, then sends it with the version and shows the new status', async () => {
    const { sent, user } = await openUser(danWithPositions());

    await user.click(screen.getByRole('button', { name: 'Deactivate' }));
    const dialog = await screen.findByRole('dialog', { name: 'Deactivate Dan Finance' });
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));
    expect(await within(dialog).findByText(/Give a reason/)).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.type(within(dialog).getByRole('textbox', { name: /Reason/ }), 'Moved to a partner firm');
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await screen.findByText('Dan Finance was deactivated.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'POST',
        path: '/api/users/u-dan/deactivate',
        ifMatch: '"5"',
        body: { reason: 'Moved to a partner firm' },
      },
    ]);
    expect(await screen.findByRole('button', { name: 'Reactivate' })).toBeInTheDocument();
    expect(screen.getByText('Moved to a partner firm')).toBeInTheDocument();
  });

  it('reactivate sends the version', async () => {
    const { sent, user } = await openUser(danWithPositions(), 'u-eve');

    await user.click(screen.getByRole('button', { name: 'Reactivate' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Reactivate' }));

    expect(await screen.findByText('Eve Former was reactivated.')).toBeInTheDocument();
    expect(sent).toEqual([{ method: 'POST', path: '/api/users/u-eve/reactivate', ifMatch: '"9"', body: null }]);
  });

  it('someone else changed the account first: the dialog closes with a warning and the page shows it as it is now', async () => {
    const state = danWithPositions();
    const { user } = await openUser(state);
    // Another admin deactivated Dan after this page loaded: the version here is old.
    state.users = state.users.map((u) => (u.id === 'u-dan' ? { ...u, status: 'Deactivated', eTag: '"6"' } : u));

    await user.click(screen.getByRole('button', { name: 'Deactivate' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByRole('textbox', { name: /Reason/ }), 'Leaving');
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await screen.findByText(/Another administrator changed this account/)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(await screen.findByRole('button', { name: 'Reactivate' })).toBeInTheDocument(); // reloaded
  });
});

describe('positions', () => {
  it('assign offers only positions they do not hold, and sends the choice', async () => {
    const { sent, user } = await openUser(danWithPositions());

    await user.click(screen.getByRole('button', { name: 'Assign position' }));
    const dialog = await screen.findByRole('dialog', { name: 'Assign a position to Dan Finance' });
    await user.click(within(dialog).getByRole('button', { name: 'Assign' }));
    expect(within(dialog).getByText('Choose a position.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.click(within(dialog).getByRole('combobox', { name: /Position/ }));
    const options = (await screen.findAllByRole('option')).map((o) => o.textContent);
    expect(options).toEqual(['Infra Engineer, IT']); // Finance Analyst and Head of Finance are held; inactive ones never offered
    await user.click(screen.getByRole('option', { name: 'Infra Engineer, IT' }));
    await user.click(within(dialog).getByRole('checkbox', { name: 'Make this their primary position' }));
    await user.click(within(dialog).getByRole('button', { name: 'Assign' }));

    expect(await screen.findByText('Dan Finance now holds Infra Engineer.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'POST',
        path: '/api/org/assignments',
        ifMatch: null,
        body: { userId: 'u-dan', positionId: 21, makePrimary: true },
      },
    ]);
    const first = within(await screen.findByRole('list', { name: 'Current positions' })).getAllByRole('listitem')[0];
    await waitFor(() => {
      expect(first).toHaveTextContent('Infra Engineer, ITPrimary');
    });
  });

  it("someone's first position is always primary", async () => {
    const { user } = await openUser({ users: [adaUser, dan], assignments: [] });

    expect(screen.getByText(/No position\. They can sign in/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Assign position' }));
    const box = within(await screen.findByRole('dialog')).getByRole('checkbox', { name: /Primary position/ });
    expect(box).toBeChecked();
    expect(box).toBeDisabled();
    await expectNoAxeViolations();
  });

  it('make primary promotes it', async () => {
    const { sent, user } = await openUser(danWithPositions());

    await user.click(screen.getByRole('button', { name: 'Make Finance Analyst primary' }));

    expect(await screen.findByText('Finance Analyst is now the primary position.')).toBeInTheDocument();
    expect(sent.map((s) => s.path)).toEqual(['/api/org/assignments/111/make-primary']);
    await waitFor(() => {
      expect(
        within(screen.getByRole('list', { name: 'Current positions' })).getAllByRole('listitem')[0],
      ).toHaveTextContent('Finance Analyst, FinancePrimary');
    });
  });

  it('two admins promoting at once: the loser sees a warning and the page as it is now', async () => {
    const { user } = await openUser(danWithPositions());
    // The one-primary unique index refused this promotion: another admin's landed first (decision 5a).
    server.use(
      http.post(api('/api/org/assignments/:id/make-primary'), () => problem(409, 'conflict.duplicate', 'Conflict')),
    );

    await user.click(screen.getByRole('button', { name: 'Make Finance Analyst primary' }));

    expect(await screen.findByText(/Another administrator changed this account/)).toBeInTheDocument();
  });

  it('ending the primary while others remain asks which becomes primary, and sends it', async () => {
    const { sent, user } = await openUser(danWithPositions());

    await user.click(screen.getByRole('button', { name: 'End Head of Finance' }));
    const dialog = await screen.findByRole('dialog', { name: 'End Head of Finance?' });
    await user.click(within(dialog).getByRole('button', { name: 'End assignment' }));
    expect(within(dialog).getByText('Choose the new primary position.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.click(within(dialog).getByRole('radio', { name: 'Finance Analyst, Finance' }));
    await user.click(within(dialog).getByRole('button', { name: 'End assignment' }));

    expect(await screen.findByText('Dan Finance no longer holds Head of Finance.')).toBeInTheDocument();
    expect(sent).toEqual([
      { method: 'POST', path: '/api/org/assignments/112/end', ifMatch: null, body: { newPrimaryAssignmentId: 111 } },
    ]);
    expect(await screen.findByRole('list', { name: 'Past positions' })).toHaveTextContent('Head of Finance, Finance');
  });

  it('ending a position that is not primary needs no choice', async () => {
    const { sent, user } = await openUser(danWithPositions());

    await user.click(screen.getByRole('button', { name: 'End Finance Analyst' }));
    const dialog = await screen.findByRole('dialog');
    expect(within(dialog).queryByRole('radiogroup')).toBeNull();
    await user.click(within(dialog).getByRole('button', { name: 'End assignment' }));

    await screen.findByText('Dan Finance no longer holds Finance Analyst.');
    expect(sent[0]?.body).toEqual({ newPrimaryAssignmentId: null });
  });
});
