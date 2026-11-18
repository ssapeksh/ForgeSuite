import { expectNoAxeViolations } from '../../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { sampleFlows, serveFlows } from '../../../test/flows';
import { fakeAuth, renderApp } from '../../../test/render';
import { makeRule, sampleRules, serveRules } from '../../../test/rules';
import { covers, parentsOf, shadowedBy, type Rule } from './rules';

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

// One lazy chunk: load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});

async function openRules(rules: Rule[] = sampleRules()) {
  const flows = sampleFlows();
  serveFlows(flows);
  const state = { rules };
  const sent = serveRules(state, flows);
  const view = renderApp('/admin/approval-flows?tab=rules', signedIn());
  const table = await screen.findByRole('table', { name: 'Approval rules' });
  return { sent, state, table, user: userEvent.setup(), router: view.router };
}

const rowOf = (table: HTMLElement, name: string) => {
  const row = within(table)
    .getAllByRole('row')
    .find((r) => within(r).queryByText(name) !== null);
  if (!row) throw new Error(`No row for ${name}`);
  return row;
};

async function choose(user: ReturnType<typeof userEvent.setup>, dialog: HTMLElement, field: RegExp, option: string) {
  await user.click(within(dialog).getByRole('combobox', { name: field }));
  await user.click(await screen.findByRole('option', { name: option }));
}

describe('the rules tab', () => {
  it('lists rules in the order they are tried, with their conditions in words and a warning on one that can never win', async () => {
    const { table } = await openRules();

    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((r) => within(r).getAllByRole('cell')[0]?.textContent)).toEqual(['10', '20', '30', '10']);
    await waitFor(() => {
      expect(within(rowOf(table, 'Finance stock')).getAllByRole('cell')[2]).toHaveTextContent(
        'Finance and below · STOCK · 50,000 INR or more',
      );
    });
    expect(
      within(rowOf(table, 'Finance stock')).getByText(/Never used: “Finance purchases” \(order 10\)/),
    ).toBeInTheDocument();
    expect(within(rowOf(table, 'IT urgent')).queryByText(/Never used/)).toBeNull();
    expect(within(rowOf(table, 'IT urgent')).getAllByRole('cell')[2]).toHaveTextContent(
      'IT and below · Urgent priority',
    );
    expect(within(rowOf(table, 'IT urgent')).getAllByRole('cell')[5]).toHaveTextContent('System');
    expect(within(rowOf(table, 'Finance purchases')).getAllByRole('cell')[3]).toHaveTextContent('Large purchase');
    expect(within(rowOf(table, 'Retired rule')).getByText('Inactive')).toBeInTheDocument();
    expect(within(rowOf(table, 'Retired rule')).queryByRole('button', { name: /^Edit/ })).toBeNull();
    await expectNoAxeViolations();
  });

  it('the tab lives in the address', async () => {
    const { user, router } = await openRules();

    await user.click(screen.getByRole('tab', { name: 'Flows' }));

    expect(router.state.location.search).toBe('');
    expect(await screen.findByRole('table', { name: 'Approval flows' })).toBeInTheDocument();
  });
});

describe('creating and editing', () => {
  it('a new rule checks its fields, starts after the last active one, and sends "any" as null', async () => {
    const { user, sent } = await openRules();

    await user.click(screen.getByRole('button', { name: 'New rule' }));
    const dialog = await screen.findByRole('dialog', { name: 'New rule' });
    expect(within(dialog).getByRole('spinbutton', { name: /Order/ })).toHaveValue(40);
    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), 'X');
    await user.type(within(dialog).getByRole('textbox', { name: /Amount from/ }), '1000');
    await user.type(within(dialog).getByRole('textbox', { name: /Amount under/ }), '500');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));
    expect(within(dialog).getByText('At least 3 characters.')).toBeInTheDocument();
    expect(within(dialog).getByText('Choose the flow.')).toBeInTheDocument();
    expect(within(dialog).getByText(/More than the minimum/)).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await user.type(within(dialog).getByRole('textbox', { name: /Name/ }), 'L purchases');
    await user.clear(within(dialog).getByRole('textbox', { name: /Amount under/ }));
    await user.click(within(dialog).getByRole('combobox', { name: /^Flow/ }));
    expect((await screen.findAllByRole('option')).map((o) => o.textContent)).not.toContain('Old flow'); // inactive
    await user.click(screen.getByRole('option', { name: 'Large purchase' }));
    await choose(user, dialog, /Department/, 'IT');
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));

    expect(await screen.findByText('XL purchases was created.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: 'POST',
        path: '/api/approval-flow-rules',
        ifMatch: null,
        body: {
          name: 'XL purchases',
          evaluationOrder: 40,
          flowKey: 'large-purchase',
          departmentId: 2,
          requestTypeCode: null,
          minAmount: 1000,
          maxAmount: null,
          priority: null,
        },
      },
    ]);
  });

  it('editing sends the version; an order another rule has is shown on the Order field', async () => {
    const { user, sent, table } = await openRules();

    await user.click(within(rowOf(table, 'IT urgent')).getByRole('button', { name: 'Edit IT urgent' }));
    const dialog = await screen.findByRole('dialog', { name: 'Edit IT urgent' });
    const order = within(dialog).getByRole('spinbutton', { name: /Order/ });
    await user.clear(order);
    await user.type(order, '10');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      // On the Order field itself (its description), not just somewhere in the dialog.
      expect(order).toHaveAccessibleDescription('Another active rule already has that order. Choose a free number.');
    });
    await user.clear(order);
    await user.type(order, '5');
    await choose(user, dialog, /Priority/, 'High');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('IT urgent was saved.')).toBeInTheDocument();
    expect(sent.map((s) => s.ifMatch)).toEqual(['"r3-1"', '"r3-1"']);
    expect(sent[1]?.body).toMatchObject({ evaluationOrder: 5, departmentId: 2, priority: 'High', flowKey: 'default' });
  });

  it("someone else's newer version: the dialog closes with a warning", async () => {
    const { user, state, table } = await openRules();
    state.rules = state.rules.map((r) => (r.id === 3 ? { ...r, name: 'IT urgent (theirs)', eTag: '"r3-2"' } : r));

    await user.click(within(rowOf(table, 'IT urgent')).getByRole('button', { name: 'Edit IT urgent' }));
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText(/Another administrator changed the rules at the same time/)).toBeInTheDocument();
    expect(await within(table).findByText('IT urgent (theirs)')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).toBeNull();
  });
});

describe('deactivate and reactivate', () => {
  it('reactivating a rule whose order is taken now is refused in words, in the dialog', async () => {
    const { user, sent, table } = await openRules();

    await user.click(within(rowOf(table, 'Retired rule')).getByRole('button', { name: 'Reactivate Retired rule' }));
    const dialog = await screen.findByRole('dialog', { name: 'Reactivate Retired rule?' });
    await user.click(within(dialog).getByRole('button', { name: 'Reactivate' }));

    expect(await within(dialog).findByText(/Another active rule already has that order/)).toBeInTheDocument();
    expect(sent).toEqual([
      { method: 'POST', path: '/api/approval-flow-rules/4/reactivate', ifMatch: '"r4-1"', body: null },
    ]);
    await expectNoAxeViolations();
  });

  it('deactivating sends the version and the list shows it inactive', async () => {
    const { user, table } = await openRules();

    await user.click(
      within(rowOf(table, 'Finance purchases')).getByRole('button', { name: 'Deactivate Finance purchases' }),
    );
    await user.click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Deactivate' }));

    expect(await screen.findByText('Finance purchases was deactivated.')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(rowOf(table, 'Finance purchases')).getByText('Inactive')).toBeInTheDocument();
    });
    // With the earlier rule off, "Finance stock" can win again.
    expect(within(rowOf(table, 'Finance stock')).queryByText(/Never used/)).toBeNull();
  });
});

describe('which rules can never win (decision 6a)', () => {
  // Finance (1) › Payables (4); IT (2)
  const parents = parentsOf([
    {
      id: 1,
      code: 'FIN',
      name: 'Finance',
      isActive: true,
      children: [{ id: 4, code: 'AP', name: 'Payables', isActive: true, children: [] }],
    },
    { id: 2, code: 'IT', name: 'IT', isActive: true, children: [] },
  ]);
  const rule = (id: number, order: number, fields: Partial<Rule> = {}) =>
    makeRule({ id, name: `Rule ${String(id)}`, evaluationOrder: order, flowKey: 'default', ...fields });

  it('an earlier rule for a parent department covers a later one for a department below it, not the other way round', () => {
    expect(covers(rule(1, 10, { departmentId: 1 }), rule(2, 20, { departmentId: 4 }), parents)).toBe(true);
    expect(covers(rule(1, 10, { departmentId: 4 }), rule(2, 20, { departmentId: 1 }), parents)).toBe(false);
    expect(covers(rule(1, 10, { departmentId: 1 }), rule(2, 20, {}), parents)).toBe(false); // "any department" is wider
  });

  it('amount bands: a wider band covers a narrower one; a band never covers "no band" (requests without an amount)', () => {
    const wide = rule(1, 10, { minAmount: 0, maxAmount: 100_000 });
    expect(covers(wide, rule(2, 20, { minAmount: 10_000, maxAmount: 50_000 }), parents)).toBe(true);
    expect(covers(wide, rule(2, 20, { minAmount: 50_000, maxAmount: 200_000 }), parents)).toBe(false);
    expect(covers(wide, rule(2, 20, { minAmount: 50_000 }), parents)).toBe(false); // open-ended above
    expect(covers(wide, rule(2, 20), parents)).toBe(false);
    expect(covers(rule(1, 10), rule(2, 20, { minAmount: 50_000 }), parents)).toBe(true); // no band = any amount
  });

  it('only active rules count, in evaluation order, and the first covering rule is the one named', () => {
    const found = shadowedBy(
      [
        rule(3, 30, { requestTypeCode: 'STOCK', priority: 'High' }),
        rule(1, 10, { requestTypeCode: 'STOCK', isActive: false }),
        rule(2, 20, { requestTypeCode: 'STOCK' }),
        rule(4, 5, {}),
      ],
      parents,
    );
    expect([...found.entries()].map(([id, winner]) => [id, winner.id])).toEqual([
      [2, 4],
      [3, 4],
    ]);
  });
});
