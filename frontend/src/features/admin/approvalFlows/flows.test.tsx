import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { fixedPosition, makeFlow, sampleFlows, serveFlows, type FlowState } from '../../../test/flows';
import { fakeAuth, renderApp } from '../../../test/render';
import { api, makeMe, server } from '../../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// One lazy chunk: load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});

function open(path: string, state: FlowState = sampleFlows()) {
  const sent = serveFlows(state);
  const view = renderApp(path, signedIn());
  return { sent, state, user: userEvent.setup(), router: view.router };
}

const step = (n: number) => screen.getByRole('group', { name: `Step ${String(n)}` });

async function choose(user: ReturnType<typeof userEvent.setup>, within_: HTMLElement, field: RegExp, option: string) {
  await user.click(within(within_).getByRole('combobox', { name: field }));
  await user.click(await screen.findByRole('option', { name: option }));
}

describe('who can see it', () => {
  it('admins find Approval flows in the Admin menu', async () => {
    open('/admin/approval-flows');
    await screen.findByRole('table', { name: 'Approval flows' });
    await userEvent.click(screen.getByRole('button', { name: /^Admin, / }));
    expect(screen.getByRole('menuitem', { name: 'Approval flows' })).toHaveAttribute('href', '/admin/approval-flows');
  });

  it('a non-admin gets "no access"', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));
    renderApp('/admin/approval-flows', signedIn());
    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
  });
});

describe('the list', () => {
  it('shows the current version of every flow, with status and who saved it', async () => {
    open('/admin/approval-flows');

    const table = await screen.findByRole('table', { name: 'Approval flows' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(
      rows.map((r) =>
        within(r)
          .getAllByRole('cell')
          .map((c) => c.textContent),
      ),
    ).toEqual([
      ['Default: manager approval', 'default', '1', '1', 'DefaultActive', 'System'],
      ['Large purchase', 'large-purchase', '3', '2', 'Active', 'Bo Admin'],
      ['Old flow', 'old-flow', '1', '1', 'Inactive', 'Ada Admin'],
    ]);
    expect(within(table).getByRole('link', { name: 'Large purchase' })).toHaveAttribute(
      'href',
      '/admin/approval-flows/large-purchase',
    );
    await expectNoAxeViolations();
  });
});

describe('a flow', () => {
  it('describes each step in words and lists every version with who saved it', async () => {
    open('/admin/approval-flows/large-purchase');

    const steps = await screen.findByRole('list', { name: 'Steps' });
    await within(steps).findByText(/Head of Finance \(Finance\)/); // the name arrives with the org data
    expect(
      within(steps)
        .getAllByRole('listitem')
        .map((i) => i.textContent),
    ).toEqual([
      '1 · ManagerOne level up the reporting line',
      '2 · Finance approvalHead of Finance (Finance), wherever it sits',
      '3 · Senior sign-offThe first position up the reporting line with rank 30 or more',
    ]);
    const versions = await screen.findByRole('list', { name: 'Versions' });
    const items = within(versions).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent(
      /^Version 2 \(current\).*by Bo Admin · Manager → Finance approval → Senior sign-off$/,
    );
    expect(items[1]).toHaveTextContent(/^Version 1.*by Ada Admin · Manager approval$/);
    await expectNoAxeViolations();
  });

  it("the default flow can be edited but not deactivated; an inactive one can't be edited until it's reactivated", async () => {
    const { user, sent } = open('/admin/approval-flows/default');
    await screen.findByRole('heading', { level: 1, name: 'Default: manager approval' });
    expect(screen.getByRole('link', { name: 'Edit' })).toHaveAttribute('href', '/admin/approval-flows/default/edit');
    expect(screen.queryByRole('button', { name: 'Deactivate' })).toBeNull();

    await user.click(screen.getByRole('link', { name: /All approval flows/ }));
    await user.click(await screen.findByRole('link', { name: 'Old flow' }));
    expect(await screen.findByText(/This flow is deactivated/)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Edit' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Reactivate' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Reactivate' }));

    expect(await screen.findByText('Old flow was reactivated.')).toBeInTheDocument();
    expect(sent).toEqual([
      { method: 'POST', path: '/api/approval-flows/old-flow/reactivate', ifMatch: '"old-flow-1"', body: null },
    ]);
    expect(await screen.findByRole('link', { name: 'Edit' })).toBeInTheDocument();
  });

  it('deactivating a flow that rules still use is refused in words, in the dialog', async () => {
    const { user } = open('/admin/approval-flows/large-purchase');

    await user.click(await screen.findByRole('button', { name: 'Deactivate' }));
    const dialog = await screen.findByRole('dialog', { name: 'Deactivate Large purchase?' });
    await user.click(within(dialog).getByRole('button', { name: 'Deactivate' }));

    expect(await within(dialog).findByText(/Active rules still route requests to this flow/)).toBeInTheDocument();
    await expectNoAxeViolations();
  });
});

describe('the editor', () => {
  it('a new flow checks the key, the name and each step, then sends only each kind’s parameter', async () => {
    const { user, sent, router } = open('/admin/approval-flows/new');
    await screen.findByRole('heading', { level: 1, name: 'New approval flow' });

    await user.type(screen.getByRole('textbox', { name: /Key/ }), 'Big Buys');
    await user.click(screen.getByRole('button', { name: 'Add step' }));
    const levels = within(step(2)).getByRole('spinbutton', { name: /Levels up/ });
    await user.clear(levels);
    await user.type(levels, '0');
    await choose(user, step(1), /Approver/, 'A fixed position');
    await user.click(screen.getByRole('button', { name: 'Create flow' }));

    expect(await screen.findByText(/Lower-case letters, digits and hyphens/)).toBeInTheDocument();
    expect(screen.getByText('At least 3 characters.')).toBeInTheDocument();
    expect(within(step(1)).getByText('Choose the position.')).toBeInTheDocument();
    expect(within(step(2)).getByText('Give the step a name.')).toBeInTheDocument();
    expect(within(step(2)).getByText('A whole number from 1 to 10.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    const key = screen.getByRole('textbox', { name: /Key/ });
    await user.clear(key);
    await user.type(key, 'big-buys');
    await user.type(screen.getByRole('textbox', { name: /^Name/ }), 'Big buys');
    await choose(user, step(1), /Position/, 'Head of Finance (Finance)');
    await user.type(within(step(2)).getByRole('textbox', { name: /Step name/ }), 'Manager');
    await user.clear(levels);
    await user.type(levels, '2');
    await user.click(screen.getByRole('button', { name: 'Create flow' }));

    expect(await screen.findByText('Big buys was created.')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin/approval-flows/big-buys');
    expect(sent[0]?.body).toEqual({
      key: 'big-buys',
      name: 'Big buys',
      steps: [
        { name: 'Manager approval', kind: 'FixedPosition', levelsUp: null, minRank: null, positionId: 12 },
        { name: 'Manager', kind: 'ReportingLine', levelsUp: 2, minRank: null, positionId: null },
      ],
    });
  });

  it('editing reorders, removes and changes steps, and saves the next version on top of the one shown', async () => {
    const { user, sent } = open('/admin/approval-flows/large-purchase/edit');
    await screen.findByText(/Saving adds version 3/);

    await user.click(screen.getByRole('button', { name: 'Move step 3 up' })); // Senior sign-off before Finance approval
    await user.click(screen.getByRole('button', { name: 'Remove step 1' })); // drop Manager
    await choose(user, step(2), /Approver/, 'A fixed position');
    await user.click(within(step(2)).getByRole('combobox', { name: /Position/ }));
    const offered = (await screen.findAllByRole('option')).map((o) => o.textContent);
    expect(offered).not.toContain('Retired role (Finance)'); // inactive positions aren't offered
    await user.click(screen.getByRole('option', { name: 'Infra Engineer (IT)' }));
    await user.click(screen.getByRole('button', { name: 'Save new version' }));

    expect(await screen.findByText('Saved as version 3.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'PUT',
        path: '/api/approval-flows/large-purchase',
        ifMatch: '"large-purchase-2"',
        body: {
          name: 'Large purchase',
          steps: [
            { name: 'Senior sign-off', kind: 'UpToRank', levelsUp: null, minRank: 30, positionId: null },
            { name: 'Finance approval', kind: 'FixedPosition', levelsUp: null, minRank: null, positionId: 21 },
          ],
        },
      },
    ]);
  });

  it("someone else's newer version: nothing is saved, and Reload shows theirs", async () => {
    const state = sampleFlows();
    const { user } = open('/admin/approval-flows/large-purchase/edit', state);
    await screen.findByText(/Saving adds version 3/);
    // Another admin saves version 3 meanwhile.
    state.versions = state.versions.map((v) =>
      v.key === 'large-purchase' && v.isCurrent ? { ...v, isCurrent: false } : v,
    );
    state.versions.push(makeFlow({ key: 'large-purchase', name: 'Large purchase (theirs)', version: 3 }));

    await user.click(screen.getByRole('button', { name: 'Save new version' }));

    expect(await screen.findByText(/Another administrator saved a newer version/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reload' }));
    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: /^Name/ })).toHaveValue('Large purchase (theirs)');
    });
    expect(screen.getByText(/Saving adds version 4/)).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('a position the server says is inactive is marked on the step that uses it', async () => {
    const state = sampleFlows();
    // The org changed: the editor still offers Retired role (13) because this flow already uses it.
    state.versions = state.versions.map((v) =>
      v.key === 'large-purchase' && v.isCurrent ? { ...v, steps: [fixedPosition(1, 'Finance approval', 13)] } : v,
    );
    const { user } = open('/admin/approval-flows/large-purchase/edit', state);
    await screen.findByText(/Saving adds version 3/);

    await user.click(screen.getByRole('button', { name: 'Save new version' }));

    expect(await within(step(1)).findByText('That position is inactive now. Choose another one.')).toBeInTheDocument();
  });
});
