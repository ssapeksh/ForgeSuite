import { choose, expect, notice, test, unique } from '../support/fixtures';

// FlowForge in the browser: draft, edit, submit, decide (ADR-010 routing: alice's reporting line goes to bob).

test('alice drafts, edits and submits a request; bob approves it with a comment; the timeline names them', async ({ as }) => {
  const title = unique('Standing desk');
  const alice = await as('alice');

  await alice.goto('/requests/new');
  await alice.getByLabel('Title').fill(`${title} (draft)`);
  await alice.getByLabel('Description').fill('My back hurts after long incident calls.');
  await choose(alice, 'Priority', 'High');
  await alice.getByRole('button', { name: 'Save draft' }).click();

  await expect(alice).toHaveURL(/\/requests\/[0-9a-f-]{36}$/);
  await expect(alice.getByRole('heading', { level: 1, name: `${title} (draft)` })).toBeVisible();
  await expect(alice.getByText('Draft', { exact: true }).first()).toBeVisible();
  const requestUrl = alice.url();

  // Edit the draft (If-Match under the hood, ADR-004)
  await alice.getByRole('link', { name: 'Edit' }).click();
  await alice.getByLabel('Title').fill(title);
  await alice.getByRole('button', { name: 'Save draft' }).click();
  await expect(alice.getByRole('heading', { level: 1, name: title })).toBeVisible();

  await alice.getByRole('button', { name: 'Submit for approval' }).click();
  await expect(notice(alice)).toContainText('Submitted for approval.');
  // Her own request: no decision buttons for her
  await expect(alice.getByRole('button', { name: 'Approve' })).toHaveCount(0);

  const bob = await as('bob');
  await bob.goto('/requests?view=awaiting');
  await bob.getByRole('link', { name: title }).click();
  await expect(bob).toHaveURL(requestUrl);
  await bob.getByRole('button', { name: 'Approve' }).click();
  const dialog = bob.getByRole('dialog', { name: 'Approve the request' });
  await dialog.getByLabel('Comment (optional)').fill('Approved, order the adjustable one.');
  await dialog.getByRole('button', { name: 'Approve' }).click();
  await expect(notice(bob)).toContainText('Approved.');

  const history = bob.getByRole('region', { name: 'History' }).or(bob.getByLabel('History'));
  await expect(history).toContainText('Bob');
  await expect(history).toContainText('Approved, order the adjustable one.');
  await expect(history).toContainText('Alice');

  // alice sees the outcome
  await alice.reload();
  await expect(alice.getByText('Approved', { exact: true }).first()).toBeVisible();
});

test('bob rejects a request with a reason, and alice sees why', async ({ as }) => {
  const title = unique('Second monitor');
  const alice = await as('alice');
  await alice.goto('/requests/new');
  await alice.getByLabel('Title').fill(title);
  await alice.getByLabel('Description').fill('For dashboards during on-call.');
  await alice.getByRole('button', { name: 'Save and submit' }).click();
  await expect(notice(alice)).toContainText('Submitted for approval.');
  const requestUrl = alice.url();

  const bob = await as('bob');
  await bob.goto(requestUrl);
  await bob.getByRole('button', { name: 'Reject' }).click();
  const dialog = bob.getByRole('dialog', { name: 'Reject the request' });
  await expect(dialog.getByRole('button', { name: 'Reject' })).toBeDisabled(); // a reason is required
  await dialog.getByLabel('Why are you rejecting it?').fill('We have spare monitors in the store room.');
  await dialog.getByRole('button', { name: 'Reject' }).click();
  await expect(notice(bob)).toContainText('Rejected.');

  await alice.reload();
  await expect(alice.getByText('Rejected', { exact: true }).first()).toBeVisible();
  await expect(alice.getByLabel('History')).toContainText('We have spare monitors in the store room.');
});

test('the request list filters by view and status, and keeps them in the address', async ({ as }) => {
  const alice = await as('alice');
  await alice.goto('/requests');
  await alice.getByRole('tab', { name: 'Mine' }).click();
  await expect(alice).toHaveURL(/view=mine/);
  await choose(alice, 'Status', 'Approved');
  await expect(alice).toHaveURL(/status=Approved/);
  const grid = alice.getByRole('grid', { name: 'Requests' });
  await expect(grid.getByRole('row').nth(1)).toContainText('Approved');
  await alice.reload();
  await expect(alice.getByRole('tab', { name: 'Mine' })).toHaveAttribute('aria-selected', 'true');
});
