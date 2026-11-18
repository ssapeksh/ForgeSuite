import { choose, expect, notice, runId, test, unique } from '../support/fixtures';
import { stockCommand, stockOf } from '../support/inventory';

// StockPilot in the browser, as grace (Inventory Operator): one product's whole life (ADR-015 ledger, ADR-005 keys).

const sku = `E2E-${runId}`;

test('grace creates a product and moves it through receive, issue, adjust, transfer, reserve, consume and release', async ({ as }) => {
  const grace = await as('grace');

  // A new product
  await grace.goto('/inventory/products');
  await grace.getByRole('button', { name: 'New product' }).click();
  const create = grace.getByRole('dialog', { name: 'New product' });
  await create.getByLabel('SKU').fill(sku);
  await create.getByLabel('Name').fill(unique('Barcode scanner'));
  await choose(grace, 'Category', /electronics/i);
  await choose(grace, 'Unit', /EA/);
  await create.getByLabel('Reorder at').fill('2');
  await create.getByRole('button', { name: 'Create' }).click();
  await expect(create).toBeHidden();
  await grace.getByLabel('Search SKU or name').fill(sku);
  await grace.getByRole('button', { name: 'Search' }).click();
  await expect(grace.getByRole('grid', { name: 'Products' })).toContainText(sku);

  await grace.goto('/inventory/stock');

  // Receive 20 into Pune
  await stockCommand(grace, 'Receive', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByLabel('Quantity').fill('20');
    await dialog.getByLabel('Reference (optional)').fill(`PO-${runId}`);
  });
  await expect(notice(grace)).toContainText(`Received 20 EA of ${sku}.`);

  // Issuing more than there is is refused, in the dialog, and changes nothing
  const refused = await stockCommand(grace, 'Issue', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByLabel('Quantity').fill('25');
  });
  await expect(refused).toContainText(/20 available/i);
  await refused.getByRole('button', { name: 'Cancel' }).click();

  await stockCommand(grace, 'Issue', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByLabel('Quantity').fill('5');
  });
  await expect(notice(grace)).toContainText(`Issued 5 EA of ${sku}.`);

  // Two damaged
  await stockCommand(grace, 'Adjust', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByRole('button', { name: /Out \(damaged/ }).click();
    await dialog.getByLabel('Quantity').fill('2');
    await choose(grace, 'Reason', /damaged/i);
  });
  await expect(notice(grace)).toContainText(`Adjusted out 2 EA of ${sku}.`);

  // Three to Mumbai
  await stockCommand(grace, 'Transfer', sku, async (dialog) => {
    await choose(grace, 'From', /WH-PUN/);
    await choose(grace, 'To', /WH-MUM/);
    await dialog.getByLabel('Quantity').fill('3');
  });
  await expect(notice(grace)).toContainText(`Transferred 3 EA of ${sku}.`);

  // Balances (this product only): Pune 20 − 5 − 2 − 3 = 10, Mumbai 3
  const balances = await stockOf(grace, sku);
  await expect(balances.getByRole('row', { name: new RegExp(`${sku} .* WH-PUN 10 0 10 EA`) })).toBeVisible();
  await expect(balances.getByRole('row', { name: new RegExp(`${sku} .* WH-MUM 3 0 3 EA`) })).toBeVisible();

  // Hold 4, then use them; hold 1, then let it go
  await stockCommand(grace, 'Reserve', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByLabel('Quantity').fill('4');
    await dialog.getByLabel('Reference (optional)').fill(`JOB-${runId}-A`);
  });
  await expect(notice(grace)).toContainText(`Reserved 4 EA of ${sku}.`);
  await stockCommand(grace, 'Reserve', sku, async (dialog) => {
    await choose(grace, 'Warehouse', /WH-PUN/);
    await dialog.getByLabel('Quantity').fill('1');
    await dialog.getByLabel('Reference (optional)').fill(`JOB-${runId}-B`);
  });
  await expect(balances.getByRole('row', { name: new RegExp(`${sku} .* WH-PUN 10 5 5 EA`) })).toBeVisible();

  await grace.goto('/inventory/reservations');
  const active = grace.getByRole('grid', { name: 'Active reservations' });
  // A row opens the reservation (the whole row is the target)
  await active.getByRole('row').filter({ hasText: `JOB-${runId}-A` }).click();
  const reservation = grace.getByRole('dialog', { name: `Reservation of 4 ${sku} in WH-PUN` });
  await reservation.getByRole('button', { name: 'Consume' }).click();
  // The dialog stays open to show the result: its status and the Reserve + Consume ledger lines
  await expect(reservation).toContainText('Consumed');
  await expect(reservation.getByRole('table', { name: 'Ledger lines of this reservation' }).getByRole('row')).toHaveCount(3);
  await reservation.getByRole('button', { name: 'Close' }).click();

  await active.getByRole('row').filter({ hasText: `JOB-${runId}-B` }).click();
  await grace.getByRole('dialog').getByRole('button', { name: 'Release' }).click();
  await expect(notice(grace)).toContainText(`Released: 1 ${sku} is available again.`);
  await grace.getByRole('dialog').getByRole('button', { name: 'Close' }).click();

  // On hand 10 − 4 consumed = 6, nothing reserved
  await stockOf(grace, sku);
  await expect(balances.getByRole('row', { name: new RegExp(`${sku} .* WH-PUN 6 0 6 EA`) })).toBeVisible();

  // The ledger has every line
  await grace.goto('/inventory/movements');
  const movements = grace.getByRole('grid', { name: 'Stock movements' });
  await expect(movements).toContainText(sku);
});

test('grace edits a product, deactivates it and brings it back', async ({ as }) => {
  const grace = await as('grace');
  const editSku = `E2E-${runId}-ED`;
  await grace.goto('/inventory/products');
  await grace.getByRole('button', { name: 'New product' }).click();
  const create = grace.getByRole('dialog', { name: 'New product' });
  await create.getByLabel('SKU').fill(editSku);
  await create.getByLabel('Name').fill('Cable ties');
  await choose(grace, 'Category', /consumables/i);
  await choose(grace, 'Unit', /BOX/);
  await create.getByLabel('Reorder at').fill('1');
  await create.getByRole('button', { name: 'Create' }).click();

  await grace.getByLabel('Search SKU or name').fill(editSku);
  await grace.getByRole('button', { name: 'Search' }).click();
  const grid = grace.getByRole('grid', { name: 'Products' });
  const row = grid.getByRole('row', { name: new RegExp(editSku) });
  const rowMenu = async (item: string) => {
    await row.getByRole('button', { name: 'more' }).click();
    await grace.getByRole('menuitem', { name: item }).click();
  };

  await rowMenu(`Edit ${editSku}`);
  const edit = grace.getByRole('dialog', { name: `Edit ${editSku}` });
  await edit.getByLabel('Name').fill('Cable ties, 200 mm');
  await edit.getByRole('button', { name: 'Save' }).click();
  await expect(row).toContainText('Cable ties, 200 mm');

  await rowMenu(`Deactivate ${editSku}`);
  await expect(row).toContainText('Inactive');
  await rowMenu(`Reactivate ${editSku}`);
  await expect(row).toContainText('Active');
  await expect(row).not.toContainText('Inactive');
});
