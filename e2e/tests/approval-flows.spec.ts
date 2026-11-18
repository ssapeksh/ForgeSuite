import { choose, expect, notice, runId, test } from '../support/fixtures';

// Configurable approval (ADR-010): admin defines a two-step flow and a rule that sends matching requests to it;
// a matching request then needs both approvers, in order.

// A band no other run uses, so an older run's rule can't catch this run's request (first match wins).
const amount = 900_000 + (Date.now() % 90_000);
const order = 1_000 + (Date.now() % 50_000);

test('a rule routes a large purchase through two approvers: the manager, then the Head of Finance', async ({ as }) => {
  const admin = await as('admin');
  const flowName = `Big purchase ${runId}`;
  const ruleName = `Big purchases ${runId}`;

  // The flow
  await admin.goto('/admin/approval-flows/new');
  await admin.getByLabel('Key').fill(`e2e-${runId.toLowerCase()}`);
  await admin.getByLabel(/^Name/).fill(flowName); // "Name *" (required), not "Step name"
  const step1 = admin.getByRole('group', { name: 'Step 1' });
  await step1.getByLabel('Step name').fill('Manager');
  await step1.getByRole('combobox', { name: 'Approver' }).click();
  await admin.getByRole('option', { name: 'Up the reporting line' }).click();
  await step1.getByLabel('Levels up').fill('1');
  await admin.getByRole('button', { name: 'Add step' }).click();
  const step2 = admin.getByRole('group', { name: 'Step 2' });
  await step2.getByLabel('Step name').fill('Finance');
  await step2.getByRole('combobox', { name: 'Approver' }).click();
  await admin.getByRole('option', { name: 'A fixed position' }).click();
  await step2.getByRole('combobox', { name: 'Position' }).click();
  await admin.getByRole('option', { name: /Head of Finance/ }).click();
  await admin.getByRole('button', { name: 'Create flow' }).click();
  await expect(notice(admin)).toContainText(`${flowName} was created.`);

  // The rule
  await admin.goto('/admin/approval-flows?tab=rules');
  await admin.getByRole('tab', { name: 'Rules' }).click();
  await admin.getByRole('button', { name: 'New rule' }).click();
  const rule = admin.getByRole('dialog', { name: 'New rule' });
  await rule.getByLabel('Name').fill(ruleName);
  await rule.getByLabel('Order').fill(String(order));
  await choose(admin, 'Flow', flowName);
  await choose(admin, 'Request type', /purchase/i);
  await rule.getByLabel('Amount from').fill(String(amount));
  await rule.getByLabel('Amount under').fill(String(amount + 1));
  await rule.getByRole('button', { name: 'Create' }).click();
  await expect(rule).toBeHidden();
  const rules = admin.getByRole('table', { name: 'Approval rules' });
  await expect(rules).toContainText(ruleName);

  try {
    // alice's matching purchase
    const alice = await as('alice');
    await alice.goto('/requests/new');
    await alice.getByLabel('Title').fill(`Server rack ${runId}`);
    await alice.getByLabel('Description').fill('The old rack is full.');
    await choose(alice, 'Type', /purchase/i);
    await alice.getByLabel('Amount (optional)').fill(String(amount));
    await alice.getByRole('button', { name: 'Save and submit' }).click();
    await expect(notice(alice)).toContainText('Submitted for approval.');
    const steps = alice.getByLabel('Approval steps');
    await expect(steps).toContainText('Manager');
    await expect(steps).toContainText('Finance');
    const requestUrl = alice.url();

    // Step 1: bob (her manager). Still pending afterwards.
    const bob = await as('bob');
    await bob.goto(requestUrl);
    await bob.getByRole('button', { name: 'Approve' }).click();
    await bob.getByRole('dialog').getByRole('button', { name: 'Approve' }).click();
    await expect(notice(bob)).toContainText('Approved.');
    await bob.reload();
    await expect(bob.getByRole('button', { name: 'Approve' })).toHaveCount(0); // his part is done

    // Step 2: erin (Head of Finance) finishes it
    const erin = await as('erin');
    await erin.goto('/requests?view=awaiting');
    await erin.getByRole('link', { name: `Server rack ${runId}` }).click();
    await erin.getByRole('button', { name: 'Approve' }).click();
    await erin.getByRole('dialog').getByRole('button', { name: 'Approve' }).click();
    await expect(notice(erin)).toContainText('Approved.');
    await expect(erin.getByLabel('History')).toContainText('Erin');
  } finally {
    // Keep the rule list clean for the next run (and for people)
    await admin.reload();
    await admin.getByRole('tab', { name: 'Rules' }).click();
    await admin.getByRole('button', { name: `Deactivate ${ruleName}` }).click();
    await admin.getByRole('dialog').getByRole('button', { name: 'Deactivate' }).click();
    await expect(rules.getByRole('row').filter({ hasText: ruleName })).toContainText('Inactive');
  }
});
