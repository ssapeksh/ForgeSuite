import { expect, type Locator, type Page } from '@playwright/test';
import { choose, notice } from './fixtures';

export type StockCommand = 'Receive' | 'Issue' | 'Adjust' | 'Transfer' | 'Reserve';

/** Creates a product on Inventory › Products (an operator or admin). */
export async function createProduct(page: Page, sku: string, name: string, category = /electronics/i, unit = /EA/): Promise<void> {
  await page.goto('/inventory/products');
  await page.getByRole('button', { name: 'New product' }).click();
  const dialog = page.getByRole('dialog', { name: 'New product' });
  await dialog.getByLabel('SKU').fill(sku);
  await dialog.getByLabel('Name').fill(name);
  await choose(page, 'Category', category);
  await choose(page, 'Unit', unit);
  await dialog.getByLabel('Reorder at').fill('1');
  await dialog.getByRole('button', { name: 'Create' }).click();
  await expect(dialog).toBeHidden();
}

/** Opens a stock command from Inventory › Stock, picks the product by SKU, lets `fill` do the rest, and sends it. */
export async function stockCommand(page: Page, button: StockCommand, sku: string, fill: (dialog: Locator) => Promise<void>): Promise<Locator> {
  await page.getByRole('main').getByRole('button', { name: button, exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Product').fill(sku);
  await page.getByRole('option', { name: new RegExp(`^${sku}`) }).click();
  await fill(dialog);
  await dialog.getByRole('button', { name: button, exact: true }).click();
  return dialog;
}

/**
 * Opens Inventory › Stock filtered to one product (Products › "Stock of SKU") and returns its balances grid. Lists are
 * paged and keep growing across runs on the same stack: a test must narrow them to its own data (ISSUE-112).
 */
export async function stockOf(page: Page, sku: string): Promise<Locator> {
  await page.goto('/inventory/products');
  await page.getByLabel('Search SKU or name').fill(sku);
  await page.getByRole('button', { name: 'Search' }).click();
  await page.getByRole('grid', { name: 'Products' }).getByRole('button', { name: `Stock of ${sku}` }).click();
  await expect(page).toHaveURL(/\/inventory\/stock\?.*productId=/);
  return page.getByRole('grid', { name: 'Stock balances' });
}

/** Receives `quantity` of `sku` into `warehouse` (e.g. /WH-PUN/) and waits for the confirmation. */
export async function receive(page: Page, sku: string, quantity: number, warehouse: RegExp = /WH-PUN/): Promise<void> {
  await page.goto('/inventory/stock');
  await stockCommand(page, 'Receive', sku, async (dialog) => {
    await choose(page, 'Warehouse', warehouse);
    await dialog.getByLabel('Quantity').fill(String(quantity));
  });
  await expect(notice(page)).toContainText(`Received ${quantity} EA of ${sku}.`);
}
