import { randomUUID } from 'node:crypto';
import { request, type APIRequestContext, type Page } from '@playwright/test';
import { choose, expect, test } from '../support/fixtures';
import { DemoPassword } from '../support/personas';

// README screenshots (P7-4): run on a FRESH stack (`down -v`, `up -d`), then `npm run screenshots`.
// Seeds a small, realistic story through the API, then photographs the main screens.

const out = (name: string) => `../docs/screenshots/${name}.png`;

async function api(baseURL: string, username: string): Promise<APIRequestContext> {
  const keycloak = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const token = await keycloak.post('/auth/realms/forgesuite/protocol/openid-connect/token', {
    form: { grant_type: 'password', client_id: 'forgesuite-dev-cli', username, password: DemoPassword },
  });
  const { access_token } = (await token.json()) as { access_token: string };
  await keycloak.dispose();
  return request.newContext({ baseURL, ignoreHTTPSErrors: true, extraHTTPHeaders: { Authorization: `Bearer ${access_token}` } });
}

async function json<T>(response: Promise<{ ok(): boolean; status(): number; json(): Promise<unknown>; text(): Promise<string>; headers(): Record<string, string> }>): Promise<{ body: T; etag: string }> {
  const r = await response;
  if (!r.ok()) throw new Error(`${r.status()}: ${await r.text()}`);
  return { body: (await r.json()) as T, etag: r.headers()['etag'] ?? '' };
}

async function settle(page: Page) {
  await page.waitForLoadState('networkidle');
  await page.waitForTimeout(800); // let charts, chips and grids finish their layout
}

test('seed a realistic story and capture the README screenshots', async ({ page, as, baseURL }) => {
  const base = baseURL!;
  type Item = { id: string; sku: string };
  type Warehouse = { id: string; code: string };

  // ---- Stock in the warehouses (grace)
  const grace = await api(base, 'grace');
  const products = (await json<{ items: Item[] }>(grace.get('/api/products?pageSize=50'))).body.items;
  const warehouses = (await json<Warehouse[]>(grace.get('/api/warehouses'))).body;
  const id = (sku: string) => products.find((p) => p.sku === sku)!.id;
  const wh = (code: string) => warehouses.find((w) => w.code === code)!.id;
  for (const [sku, code, quantity, reference] of [
    ['LAP-001', 'WH-PUN', 12, 'PO-2026-114'],
    ['MON-027', 'WH-PUN', 8, 'PO-2026-114'],
    ['CHR-001', 'WH-MUM', 6, 'PO-2026-118'],
    ['PPR-A4', 'WH-PUN', 40, 'PO-2026-121'],
    ['CLN-001', 'WH-MUM', 20, 'PO-2026-121'],
  ] as const) {
    await json(grace.post('/api/inventory/receipts', { data: { productId: id(sku), warehouseId: wh(code), quantity, reference }, headers: { 'Idempotency-Key': randomUUID() } }));
  }

  // ---- Requests (alice raises, bob approves the laptops: stock is reserved)
  const alice = await api(base, 'alice');
  const raise = async (data: object, submit = true) => {
    const created = await json<{ id: string }>(alice.post('/api/requests', { data }));
    if (submit) await json(alice.post(`/api/requests/${created.body.id}/submit`, { headers: { 'If-Match': created.etag } }));
    return created.body.id;
  };
  const laptops = await raise({
    title: 'Laptops for two new joiners',
    description: 'Two engineers join the infrastructure team on 1 December.',
    requestTypeCode: 'STOCK',
    priority: 'High',
    lines: [{ productId: id('LAP-001'), warehouseId: wh('WH-PUN'), quantity: 2 }, { productId: id('MON-027'), warehouseId: wh('WH-PUN'), quantity: 2 }],
  });
  await raise({ title: 'Team offsite in Lonavala', description: 'Two-day planning offsite for the infrastructure team.', requestTypeCode: 'PURCHASE', amount: 45000 });
  await raise({ title: 'Standing desk for the support room', description: 'For long incident calls.', requestTypeCode: 'GENERAL', priority: 'Low' }, false);

  const bob = await api(base, 'bob');
  const pending = await json<object>(bob.get(`/api/requests/${laptops}`));
  await json(bob.post(`/api/requests/${laptops}/approve`, { data: { comment: 'Approved. Please set them up before Monday.' }, headers: { 'If-Match': pending.etag } }));

  // ---- Incidents (alice and frank report)
  const vpn = (await json<{ id: string }>(alice.post('/api/incidents', { data: { title: 'VPN drops every 30 minutes', description: 'Since this morning the VPN disconnects every half hour for the whole floor.', categoryId: 1, priority: 'P2High' } }))).body.id;
  const frank = await api(base, 'frank');
  await json(frank.post('/api/incidents', { data: { title: 'Payroll export times out', description: 'The monthly export stops after 5 minutes.', categoryId: 1, priority: 'P3Medium' } }));

  // ---- A partner with an API key and some usage (admin)
  const admin = await api(base, 'admin');
  const me = (await json<{ id: string }>(admin.get('/api/users/me'))).body;
  const client = await json<{ id: string }>(admin.post('/api/clients', { data: { name: 'Acme Logistics', description: 'Reads stock levels for delivery planning.', ownerUserId: me.id, contactEmail: 'integrations@acme.example' } }));
  const scoped = await json(admin.put(`/api/clients/${client.body.id}/scopes`, { data: { scopes: ['stock.read'] }, headers: { 'If-Match': client.etag } }));
  void scoped;
  const issued = await json<{ apiKey: string }>(admin.post(`/api/clients/${client.body.id}/keys`, { data: {} }));
  const partner = await request.newContext({ baseURL: base, ignoreHTTPSErrors: true, extraHTTPHeaders: { 'X-Api-Key': issued.body.apiKey } });
  for (let i = 0; i < 12; i++) await partner.get(i % 3 === 0 ? '/external/v1/whoami' : '/external/v1/stock/balances');
  for (const context of [grace, alice, bob, frank, admin, partner]) await context.dispose();

  // ---- Support works the VPN incident in the browser (ivan assigns, heidi starts and comments)
  const ivanPage = await as('ivan');
  await ivanPage.goto(`/incidents/${vpn}`);
  await ivanPage.getByRole('button', { name: 'Assign' }).click();
  await choose(ivanPage, 'Support team member', /Heidi/);
  await ivanPage.getByRole('dialog').getByRole('button', { name: 'Assign' }).click();
  await expect(ivanPage.getByRole('button', { name: 'Reassign' })).toBeVisible();
  const heidi = await as('heidi');
  await heidi.goto(`/incidents/${vpn}`);
  await heidi.getByRole('button', { name: 'Start work' }).click();
  await heidi.getByLabel('Add a comment').fill('The VPN concentrator logs show DHCP lease exhaustion; widening the pool now.');
  await heidi.getByRole('button', { name: 'Comment', exact: true }).click();
  await expect(heidi.getByLabel('Timeline')).toContainText('DHCP lease exhaustion');

  // ---- The screenshots
  await page.goto('/');
  await settle(page);
  await page.screenshot({ path: out('01-home') });

  await page.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
  await settle(page);
  await page.screenshot({ path: out('02-sign-in-keycloak') });

  const adminPage = await as('admin');
  await settle(adminPage);
  await adminPage.screenshot({ path: out('03-dashboard-admin'), fullPage: true });

  const alicePage = await as('alice');
  await alicePage.goto('/requests');
  await settle(alicePage);
  await alicePage.screenshot({ path: out('04-requests') });

  await alicePage.goto(`/requests/${laptops}`);
  await settle(alicePage);
  await alicePage.screenshot({ path: out('05-request-detail'), fullPage: true });

  await alicePage.goto('/requests/new');
  await alicePage.getByLabel('Title').fill('Monitors for the support room');
  await alicePage.getByLabel('Description').fill('Second screens for the on-call desk.');
  await choose(alicePage, 'Type', /stock/i);
  await alicePage.getByRole('button', { name: 'Add a line' }).click();
  const line = alicePage.getByRole('group', { name: 'Line 1' });
  await line.getByLabel('Product').fill('MON');
  await alicePage.getByRole('option', { name: /^MON-027/ }).click();
  await line.getByRole('combobox', { name: 'Warehouse' }).click();
  await alicePage.getByRole('option', { name: /WH-PUN/ }).click();
  await line.getByLabel('Quantity').fill('3');
  await settle(alicePage);
  await alicePage.screenshot({ path: out('06-new-stock-request'), fullPage: true });

  const gracePage = await as('grace');
  await gracePage.goto('/inventory/stock');
  await settle(gracePage);
  await gracePage.screenshot({ path: out('07-stock') });

  await heidi.reload();
  await settle(heidi);
  await heidi.screenshot({ path: out('08-incident'), fullPage: true });

  await adminPage.goto('/admin/organisation');
  await adminPage.getByRole('treeitem', { name: /^Information Technology/ }).first().click();
  await settle(adminPage);
  await adminPage.screenshot({ path: out('09-organisation') });

  await adminPage.goto('/admin/approval-flows/default');
  await settle(adminPage);
  await adminPage.screenshot({ path: out('10-approval-flow') });

  await adminPage.goto(`/admin/api-clients/${client.body.id}?tab=usage`);
  await settle(adminPage);
  await adminPage.screenshot({ path: out('11-api-client-usage') });
});
