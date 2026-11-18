import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../../../api/client';
import { fakeAuth, renderApp } from '../../../test/render';
import { api, makeMe, makeUser, orgHandlers, problem, server, usersHandler } from '../../../test/server';

const admin = makeMe({ displayName: 'Ada Admin', roles: ['Admin', 'Requester'], assignments: [] });
const bea = makeUser({ id: 'bea', displayName: 'Bea Newcomer', eTag: '"7"' });
const carl = makeUser({ id: 'carl', displayName: 'Carl Late', email: null, createdAtUtc: '2026-10-31T08:00:00Z' });

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// The page is a lazy route that pulls in the data grid; transforming that module the first time takes about a second,
// right at findBy's default timeout (ISSUE-039). Load it once up front so every test measures the page, not the import.
beforeAll(async () => {
  await import('./RegistrationsPage');
});

/** Pending/Rejected lists that a test can change between calls (e.g. after an approval). */
function registrations(initial: Partial<Record<Schemas['UserStatus'], Schemas['UserDto'][]>>) {
  const lists = { ...initial };
  server.use(
    http.get(api('/api/users/me'), () => HttpResponse.json(admin)),
    usersHandler(lists),
    ...orgHandlers(),
  );
  return lists;
}

async function openRow(name: string, action: 'Approve' | 'Reject') {
  const button = await screen.findByRole('button', { name: `${action} ${name}` });
  await userEvent.click(button);
  return screen.findByRole('dialog');
}

describe('who can see it', () => {
  it('a non-admin gets no link and a "no access" page', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));

    renderApp('/admin/registrations', signedIn());

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Admin/ })).toBeNull();
  });

  it('an admin sees the pending list, oldest first, and the count in the top bar', async () => {
    registrations({ Pending: [carl, bea] });

    renderApp('/admin/registrations', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Pending registrations' });
    await within(grid).findByText('Bea Newcomer');
    const names = within(grid)
      .getAllByRole('row')
      .slice(1)
      .map((row) => within(row).getAllByRole('gridcell')[0]?.textContent);
    expect(names).toEqual(['Bea Newcomer', 'Carl Late']);
    // The count is on the Admin menu button (P4-4), and again on the Registrations item inside it.
    await userEvent.click(screen.getByRole('button', { name: 'Admin, 2 registrations waiting' }));
    expect(screen.getByRole('menuitem', { name: 'Registrations (2 waiting)' })).toHaveAttribute(
      'href',
      '/admin/registrations',
    );
    expect(screen.getByRole('menuitem', { name: 'API clients' })).toHaveAttribute('href', '/admin/api-clients');
    await expectNoAxeViolations();
  });
});

describe('approve', () => {
  it('assigns the chosen position, sends the row version, and refreshes the list', async () => {
    const lists = registrations({ Pending: [bea] });
    let sent: { ifMatch: string | null; body: unknown } | undefined;
    server.use(
      http.post(api('/api/users/:id/approve'), async ({ request }) => {
        sent = { ifMatch: request.headers.get('If-Match'), body: await request.json() };
        lists.Pending = [];
        return HttpResponse.json(makeUser({ id: 'bea', status: 'Active' }));
      }),
    );
    renderApp('/admin/registrations', signedIn());
    const user = userEvent.setup();

    const dialog = await openRow('Bea Newcomer', 'Approve');
    await user.click(within(dialog).getByRole('combobox', { name: 'Position (optional)' }));
    // Only active positions in active departments are offered.
    expect(screen.queryByRole('option', { name: 'Retired role' })).toBeNull();
    expect(screen.queryByRole('option', { name: 'In a closed unit' })).toBeNull();
    await user.click(await screen.findByRole('option', { name: 'Head of Finance' }));
    await user.click(within(dialog).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Bea Newcomer approved as Head of Finance, Finance.')).toBeInTheDocument();
    expect(sent).toEqual({ ifMatch: '"7"', body: { positionId: 12 } });
    expect(await screen.findByText('No registrations are waiting.')).toBeInTheDocument();
  });

  it('without a position: warns first, then approves with positionId null', async () => {
    registrations({ Pending: [bea] });
    let body: unknown;
    server.use(
      http.post(api('/api/users/:id/approve'), async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(makeUser({ status: 'Active' }));
      }),
    );
    renderApp('/admin/registrations', signedIn());

    const dialog = await openRow('Bea Newcomer', 'Approve');
    expect(within(dialog).getByText(/can't raise or approve requests/)).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Bea Newcomer approved, without a position.')).toBeInTheDocument();
    expect(body).toEqual({ positionId: null });
  });

  it('a problem the admin can fix stays in the dialog', async () => {
    registrations({ Pending: [bea] });
    server.use(http.post(api('/api/users/:id/approve'), () => problem(409, 'assignment.position_inactive')));
    renderApp('/admin/registrations', signedIn());

    const dialog = await openRow('Bea Newcomer', 'Approve');
    await userEvent.click(within(dialog).getByRole('button', { name: 'Approve' }));

    expect(
      await within(dialog).findByText('That position has been deactivated. Choose another one.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    await expectNoAxeViolations();
  });
});

describe('reject', () => {
  it('needs a reason: nothing is sent until there is one', async () => {
    registrations({ Pending: [bea] });
    const rejected = vi.fn();
    server.use(
      http.post(api('/api/users/:id/reject'), async ({ request }) => {
        rejected(await request.json());
        return HttpResponse.json(makeUser({ status: 'Rejected' }));
      }),
    );
    renderApp('/admin/registrations', signedIn());
    const user = userEvent.setup();

    const dialog = await openRow('Bea Newcomer', 'Reject');
    await user.type(within(dialog).getByRole('textbox', { name: /Reason/ }), '   ');
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }));
    expect(await within(dialog).findByText(/Give a reason/)).toBeInTheDocument();
    expect(rejected).not.toHaveBeenCalled();

    await user.type(within(dialog).getByRole('textbox', { name: /Reason/ }), 'Not an employee');
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }));

    expect(await screen.findByText("Bea Newcomer's registration was rejected.")).toBeInTheDocument();
    expect(rejected).toHaveBeenCalledWith({ reason: 'Not an employee' }); // trimmed by the schema
  });
});

describe('another admin got there first', () => {
  it.each([
    ['412 stale version', () => problem(412, 'concurrency.stale')],
    ['409 already decided', () => problem(409, 'user.invalid_transition')],
  ])('%s: the dialog closes with a warning and the list reloads', async (_case, answer) => {
    const lists = registrations({ Pending: [bea] });
    server.use(
      http.post(api('/api/users/:id/reject'), () => {
        lists.Pending = []; // what the other admin did
        return answer();
      }),
    );
    renderApp('/admin/registrations', signedIn());
    const user = userEvent.setup();

    const dialog = await openRow('Bea Newcomer', 'Reject');
    await user.type(within(dialog).getByRole('textbox', { name: /Reason/ }), 'Duplicate account');
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }));

    expect(
      await screen.findByText('Another administrator changed this registration. The list has been refreshed.'),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(await screen.findByText('No registrations are waiting.')).toBeInTheDocument();
  });
});

describe('rejected tab', () => {
  it('shows the reason, and offers Approve only (undoing a rejection)', async () => {
    registrations({
      Pending: [],
      Rejected: [makeUser({ id: 'dan', displayName: 'Dan Doe', status: 'Rejected', statusReason: 'Contractor' })],
    });
    renderApp('/admin/registrations?status=Rejected', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Rejected registrations' });
    expect(await within(grid).findByText('Contractor')).toBeInTheDocument();
    expect(within(grid).getByRole('button', { name: 'Approve Dan Doe' })).toBeInTheDocument();
    expect(within(grid).queryByRole('button', { name: 'Reject Dan Doe' })).toBeNull();
    await expectNoAxeViolations();
  });

  it('switching tabs puts the status in the address', async () => {
    registrations({ Pending: [bea], Rejected: [] });
    const { router } = renderApp('/admin/registrations', signedIn());

    await userEvent.click(await screen.findByRole('tab', { name: 'Rejected' }));

    expect(router.state.location.search).toBe('?status=Rejected');
    expect(await screen.findByText('No rejected registrations.')).toBeInTheDocument();
  });
});
