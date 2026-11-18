import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { sampleOrg, serveOrg, type OrgState } from '../../../test/organisation';
import { fakeAuth, renderApp } from '../../../test/render';
import { api, makeMe, server } from '../../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// One lazy chunk with the tree view: load it once so tests measure the page, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});

async function openOrg(state: OrgState = sampleOrg(), query = '') {
  const sent = serveOrg(state);
  const view = renderApp(`/admin/organisation${query}`, signedIn());
  await screen.findByRole('tree', { name: 'Departments' });
  return { sent, state, user: userEvent.setup(), router: view.router };
}

async function chooseOption(
  user: ReturnType<typeof userEvent.setup>,
  dialog: HTMLElement,
  field: RegExp,
  option: string,
) {
  await user.click(within(dialog).getByRole('combobox', { name: field }));
  await user.click(await screen.findByRole('option', { name: option }));
}

describe('who can see it', () => {
  it('admins find Organisation in the Admin menu', async () => {
    await openOrg();
    await userEvent.click(screen.getByRole('button', { name: /^Admin, / }));
    expect(screen.getByRole('menuitem', { name: 'Organisation' })).toHaveAttribute('href', '/admin/organisation');
  });

  it('a non-admin gets "no access"', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));
    renderApp('/admin/organisation', signedIn());
    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
  });
});

describe('the tree', () => {
  it('shows every department as a tree, inactive ones marked; choosing one puts it in the address and shows it', async () => {
    const { user, router } = await openOrg();

    const tree = screen.getByRole('tree', { name: 'Departments' });
    expect(
      within(tree)
        .getAllByRole('treeitem')
        .map((i) => i.firstElementChild?.textContent),
    ).toEqual(
      expect.arrayContaining([expect.stringContaining('Finance'), expect.stringContaining('Old unitInactive')]),
    );
    expect(screen.getByText('Choose a department to see its details and positions.')).toBeInTheDocument();

    await user.click(within(tree).getByText('Payables'));

    expect(router.state.location.search).toBe('?department=4');
    expect(await screen.findByRole('heading', { level: 2, name: 'Payables' })).toBeInTheDocument();
    expect(screen.getByText('FIN-AP · Finance › Payables')).toBeInTheDocument();
  });

  it('opens the department in the address directly, with its positions, holders and who changed it', async () => {
    await openOrg(sampleOrg(), '?department=1');

    expect(await screen.findByRole('heading', { level: 2, name: 'Finance' })).toBeInTheDocument();
    expect(screen.getByText(/created by System · last changed by Ada Admin/)).toBeInTheDocument();
    const table = await screen.findByRole('table', { name: 'Positions in Finance' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((r) => within(r).getAllByRole('cell')[0]?.textContent)).toEqual([
      'Head of Finance',
      'Finance Analyst',
      'Junior Analyst',
    ]);
    const [head, analyst] = rows;
    if (!(head instanceof HTMLElement) || !(analyst instanceof HTMLElement)) throw new Error('Expected position rows');
    expect(within(head).getByRole('link', { name: 'Dan Finance' })).toHaveAttribute('href', '/admin/users/u-dan');
    expect(within(analyst).getByText('Vacant')).toBeInTheDocument();
    expect(within(analyst).getAllByRole('cell')[2]).toHaveTextContent('Head of Finance'); // reports to
    await expectNoAxeViolations();
  });
});

describe('the tree from the keyboard', () => {
  it('ArrowLeft collapses a branch, ArrowRight opens it again; a new department still shows', async () => {
    const { user } = await openOrg();
    const tree = screen.getByRole('tree', { name: 'Departments' });
    const finance = within(tree)
      .getAllByRole('treeitem')
      .find((i) => i.firstElementChild?.textContent === 'Finance');
    if (!finance) throw new Error('No Finance item');

    await user.click(within(finance).getByText('Finance'));
    await user.keyboard('{ArrowLeft}');
    expect(finance).toHaveAttribute('aria-expanded', 'false');
    await user.keyboard('{ArrowRight}');
    expect(finance).toHaveAttribute('aria-expanded', 'true');

    // Created while the tree is on screen: it appears without a warning (expansion is controlled).
    await user.click(screen.getByRole('button', { name: 'New sub-department' }));
    const dialog = await screen.findByRole('dialog', { name: 'New department' });
    await user.type(within(dialog).getByRole('textbox', { name: /Code/ }), 'FIN-AR');
    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), 'Receivables');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));
    expect(await within(tree).findByText('Receivables')).toBeVisible();
  });
});

describe('departments', () => {
  it('a new top-level department checks the code, sends it, and is selected', async () => {
    const { sent, user, router } = await openOrg();

    await user.click(screen.getByRole('button', { name: 'New department' }));
    const dialog = await screen.findByRole('dialog', { name: 'New department' });
    await user.type(within(dialog).getByRole('textbox', { name: /Code/ }), 'x');
    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), 'Legal');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));
    expect(within(dialog).getByText('Use 2–32 letters, digits or hyphens.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.type(within(dialog).getByRole('textbox', { name: /Code/ }), 'lg');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));

    expect(await screen.findByText('Legal was created.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'POST',
        path: '/api/org/departments',
        ifMatch: null,
        body: { code: 'xlg', name: 'Legal', parentDepartmentId: null },
      },
    ]);
    await waitFor(() => {
      expect(router.state.location.search).toBe('?department=104');
    });
  });

  it('a new sub-department starts under the selected one', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=2');

    await user.click(await screen.findByRole('button', { name: 'New sub-department' }));
    const dialog = await screen.findByRole('dialog', { name: 'New department' });
    await user.type(within(dialog).getByRole('textbox', { name: /Code/ }), 'IT-OPS');
    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), 'Operations');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));

    await screen.findByText('Operations was created.');
    expect(sent[0]?.body).toEqual({ code: 'IT-OPS', name: 'Operations', parentDepartmentId: 2 });
  });

  it('editing offers no move under itself or its sub-departments, and sends the version', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=1');

    await user.click(await screen.findByRole('button', { name: 'Edit' }));
    const dialog = await screen.findByRole('dialog', { name: 'Edit Finance' });
    await user.click(within(dialog).getByRole('combobox', { name: /Parent department/ }));
    const options = (await screen.findAllByRole('option')).map((o) => o.textContent.trim());
    expect(options).toEqual(['None (top level)', 'IT']); // not Finance, not Payables (below it), not the inactive Old unit
    await user.click(screen.getByRole('option', { name: 'IT' }));
    const name = within(dialog).getByRole('textbox', { name: /Name/ });
    await user.clear(name);
    await user.type(name, 'Finance & Control');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Finance & Control was saved.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'PUT',
        path: '/api/org/departments/1',
        ifMatch: '"d1-1"',
        body: { name: 'Finance & Control', parentDepartmentId: 2 },
      },
    ]);
    expect(await screen.findByText('FIN · IT › Finance & Control')).toBeInTheDocument();
  });

  it("someone else's newer edit: the dialog closes with a warning and the page shows it as it is now", async () => {
    const { state, user } = await openOrg(sampleOrg(), '?department=2');
    await screen.findByRole('heading', { level: 2, name: 'IT' });
    state.departments = state.departments.map((d) => (d.id === 2 ? { ...d, name: 'IT Services', eTag: '"d2-2"' } : d));

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const dialog = await screen.findByRole('dialog');
    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), ' (renamed)');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText(/Another administrator changed this at the same time/)).toBeInTheDocument();
    expect(await screen.findByRole('heading', { level: 2, name: 'IT Services' })).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  it("a rule the API enforces stays in the dialog, in words: can't deactivate a department with positions", async () => {
    const { user } = await openOrg(sampleOrg(), '?department=1');

    await user.click(await screen.findByRole('button', { name: 'Deactivate' }));
    const dialog = await screen.findByRole('dialog', { name: 'Deactivate Finance?' });
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await within(dialog).findByText('Deactivate or move its sub-departments first.')).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('reactivates an inactive department, sending its version', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=3');

    await user.click(await screen.findByRole('button', { name: 'Reactivate' }));
    await user.click(
      within(await screen.findByRole('dialog', { name: 'Reactivate Old unit?' })).getByRole('button', {
        name: 'Reactivate',
      }),
    );

    expect(await screen.findByText('Old unit was reactivated.')).toBeInTheDocument();
    expect(sent).toEqual([
      { method: 'POST', path: '/api/org/departments/3/reactivate', ifMatch: '"d3-1"', body: null },
    ]);
    expect(await within(screen.getByRole('region', { name: /^Old unit/ })).findByText('Active')).toBeInTheDocument();
  });
});

describe('positions', () => {
  it('a new position checks title and rank, then sends them for this department', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=4');

    await user.click(await screen.findByRole('button', { name: 'New position' }));
    const dialog = await screen.findByRole('dialog', { name: 'New position' });
    const rank = within(dialog).getByRole('spinbutton', { name: /Rank/ });
    await user.clear(rank);
    await user.type(rank, '1001');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));
    expect(within(dialog).getByText('Give the title at least 2 characters.')).toBeInTheDocument();
    expect(within(dialog).getByText('A whole number from 0 to 1000.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.type(within(dialog).getByRole('textbox', { name: /Title/ }), 'Payables Lead');
    await user.clear(rank);
    await user.type(rank, '15');
    await chooseOption(user, dialog, /Reports to/, 'Head of Finance, Finance');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));

    expect(await screen.findByText('Payables Lead was created.')).toBeInTheDocument();
    expect(sent[0]?.body).toEqual({ departmentId: 4, title: 'Payables Lead', rank: 15, reportsToPositionId: 12 });
  });

  it('editing offers no "reports to" that would close a loop, and sends the version', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=1');

    await user.click(await screen.findByRole('button', { name: 'Edit Finance Analyst' }));
    const dialog = await screen.findByRole('dialog', { name: 'Edit Finance Analyst' });
    await user.click(within(dialog).getByRole('combobox', { name: /Reports to/ }));
    const options = (await screen.findAllByRole('option')).map((o) => o.textContent);
    // Not itself, not Junior Analyst (reports to it), not the inactive Infra Engineer.
    expect(options).toEqual(['Nobody (top of the chain)', 'Head of Finance, Finance', 'Payables Clerk, Payables']);
    await user.click(screen.getByRole('option', { name: 'Payables Clerk, Payables' }));
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Finance Analyst was saved.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'PUT',
        path: '/api/org/positions/11',
        ifMatch: '"p11-1"',
        body: { departmentId: 1, title: 'Finance Analyst', rank: 10, reportsToPositionId: 41 },
      },
    ]);
  });

  it('a held position stays active, and the dialog says what to do first', async () => {
    const { user } = await openOrg(sampleOrg(), '?department=1');

    await user.click(await screen.findByRole('button', { name: 'Deactivate Head of Finance' }));
    const dialog = await screen.findByRole('dialog', { name: 'Deactivate Head of Finance?' });
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await within(dialog).findByText(/Someone still holds this position/)).toBeInTheDocument();
  });

  it('reactivates an inactive position with its version', async () => {
    const { sent, user } = await openOrg(sampleOrg(), '?department=2');

    await user.click(await screen.findByRole('button', { name: 'Reactivate Infra Engineer' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Reactivate' }));

    expect(await screen.findByText('Infra Engineer was reactivated.')).toBeInTheDocument();
    expect(sent).toEqual([
      { method: 'POST', path: '/api/org/positions/21/reactivate', ifMatch: '"p21-1"', body: null },
    ]);
  });
});
