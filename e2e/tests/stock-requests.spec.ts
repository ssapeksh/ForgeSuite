import type { Page } from '@playwright/test';
import { choose, expect, notice, runId, test, unique } from '../support/fixtures';
import { createProduct, receive, stockOf } from '../support/inventory';

// Across modules (ADR-008): a STOCK request lists lines from StockPilot's catalog; its final approval reserves them,
// all or nothing; a shortage blocks the approval and opens one IncidentHub incident.

const sku = `E2E-${runId}-SR`;

async function raiseStockRequest(alice: Page, title: string, quantity: number): Promise<string> {
  await alice.goto('/requests/new');
  await alice.getByLabel('Title').fill(title);
  await alice.getByLabel('Description').fill('For the new joiners on Monday.');
  await choose(alice, 'Type', /stock/i);
  await alice.getByRole('button', { name: 'Add a line' }).click();
  const line = alice.getByRole('group', { name: 'Line 1' });
  await line.getByLabel('Product').fill(sku);
  await alice.getByRole('option', { name: new RegExp(`^${sku}`) }).click();
  await line.getByRole('combobox', { name: 'Warehouse' }).click();
  await alice.getByRole('option', { name: /WH-PUN/ }).click();
  await line.getByLabel('Quantity').fill(String(quantity));
  await alice.getByRole('button', { name: 'Save and submit' }).click();
  await expect(notice(alice)).toContainText('Submitted for approval.');
  return alice.url();
}

test('an approved stock request reserves its lines, and a shortage opens an incident instead', async ({ as }) => {
  const grace = await as('grace');
  await createProduct(grace, sku, unique('Docking station'));
  await receive(grace, sku, 5);

  // Enough stock: approving reserves it
  const alice = await as('alice');
  const enough = unique('Docks for the team');
  const enoughUrl = await raiseStockRequest(alice, enough, 2);
  await expect(alice.getByLabel('Lines')).toContainText(sku);

  const bob = await as('bob');
  await bob.goto(enoughUrl);
  await bob.getByRole('button', { name: 'Approve' }).click();
  await bob.getByRole('dialog', { name: 'Approve the request' }).getByRole('button', { name: 'Approve' }).click();
  await expect(notice(bob)).toContainText('Approved.');

  const balances = await stockOf(grace, sku);
  await expect(balances.getByRole('row', { name: new RegExp(`${sku} .* WH-PUN 5 2 3 EA`) })).toBeVisible();

  // Not enough: the approval is refused, the short line is shown, and an incident is reported for it
  const tooMuch = unique('Docks for the whole floor');
  const tooMuchUrl = await raiseStockRequest(alice, tooMuch, 50);
  await bob.goto(tooMuchUrl);
  await bob.getByRole('button', { name: 'Approve' }).click();
  const dialog = bob.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Approve' }).click();
  const short = dialog.getByRole('table', { name: 'Short lines' });
  await expect(short).toContainText(sku);
  await expect(short).toContainText('50');
  const incidentLink = dialog.getByRole('link', { name: /INC-\d+/ });
  await expect(incidentLink).toBeVisible();
  const incidentNumber = (await incidentLink.textContent())!.match(/INC-\d+/)![0];
  await dialog.getByRole('button', { name: 'Close' }).click();
  await expect(bob.getByText('Pending approval', { exact: false }).first()).toBeVisible(); // still waiting, nothing reserved

  await bob.goto(`/incidents?view=all`);
  await bob.getByRole('link', { name: incidentNumber }).click();
  await expect(bob.getByRole('heading', { level: 1 })).toContainText(incidentNumber);
  await expect(bob.getByRole('main')).toContainText(sku);

  // Bob turns the unfillable request down, as he would; it also keeps his "Waiting for me" queue from growing by one
  // each run (lists are paged: ISSUE-112)
  await bob.goto(tooMuchUrl);
  await bob.getByRole('button', { name: 'Reject' }).click();
  await bob.getByRole('dialog').getByLabel('Why are you rejecting it?').fill('Not enough stock; order fewer.');
  await bob.getByRole('dialog').getByRole('button', { name: 'Reject' }).click();
  await expect(notice(bob)).toContainText('Rejected.');
});
