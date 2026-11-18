import { request } from '@playwright/test';
import { expect, notice, runId, test } from '../support/fixtures';

// DevGate (ADR-006, ADR-018): a partner gets a client, a scope and a key shown once; the key works on the external API
// (through the gateway, which also limits per IP), shows up in usage, and stops working when revoked.

test('admin registers a client, issues a key shown once, the key calls the external API, and revoking it ends that', async ({ as, baseURL }) => {
  const admin = await as('admin');
  const name = `Partner ${runId}`;

  await admin.goto('/admin/api-clients');
  await admin.getByRole('button', { name: 'Register client' }).click();
  const register = admin.getByRole('dialog');
  await register.getByLabel(/^Name/).fill(name);
  await register.getByLabel('Contact email').fill(`partner.${runId.toLowerCase()}@example.test`);
  await register.getByRole('button', { name: 'Register' }).click();
  await expect(admin.getByRole('heading', { level: 1 })).toContainText(name);

  // Scope: read stock balances
  await admin.getByRole('group', { name: 'Scopes' }).getByRole('checkbox', { name: /stock\.read/ }).check();
  await admin.getByRole('button', { name: 'Save scopes' }).click();
  await expect(notice(admin)).toContainText('Scopes saved: stock.read.');

  // A key, shown exactly once: it can't be closed until it's confirmed as stored
  await admin.getByRole('tab', { name: 'Keys' }).click();
  await admin.getByRole('button', { name: 'Issue key' }).click();
  await admin.getByRole('dialog').getByRole('button', { name: 'Issue key' }).click();
  const shown = admin.getByRole('dialog', { name: 'Your new API key' });
  const apiKey = await shown.getByLabel('API key').inputValue();
  expect(apiKey).toMatch(/^fsk_/);
  await expect(shown.getByRole('button', { name: 'Close' })).toBeDisabled();
  await shown.getByRole('checkbox', { name: 'I have stored this key somewhere safe' }).check();
  await shown.getByRole('button', { name: 'Close' }).click();
  await expect(admin.getByText(apiKey)).toHaveCount(0); // gone from the page

  // The partner's side: plain HTTP with the key
  const partner = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const balances = await partner.get('/external/v1/stock/balances', { headers: { 'X-Api-Key': apiKey } });
  expect(balances.status()).toBe(200);
  const whoami = await partner.get('/external/v1/whoami', { headers: { 'X-Api-Key': apiKey } });
  expect(await whoami.json()).toMatchObject({ clientName: name });

  // Usage is written in batches (every ~2 s): the Usage tab shows the call
  await admin.getByRole('tab', { name: 'Usage' }).click();
  await expect(async () => {
    await admin.reload();
    await expect(admin.getByRole('main')).toContainText('stock/balances', { timeout: 2_000 });
  }).toPass({ timeout: 30_000 });

  // Revoke: the next call is refused
  await admin.getByRole('tab', { name: 'Keys' }).click();
  await admin.getByRole('button', { name: /^Revoke / }).first().click();
  await admin.getByRole('dialog').getByLabel('Reason (optional)').fill('Partner contract ended.');
  await admin.getByRole('dialog').getByRole('button', { name: 'Revoke' }).click();
  // Wait for THIS outcome, not any alert: an earlier one (scopes saved) may still be on screen, and the partner's call
  // must not race the revoke (it did in the first draft of this test: 200 instead of 401).
  await expect(notice(admin)).toContainText('was revoked.');
  await expect(admin.getByRole('cell', { name: 'Revoked', exact: true })).toBeVisible();
  const after = await partner.get('/external/v1/stock/balances', { headers: { 'X-Api-Key': apiKey } });
  expect(after.status()).toBe(401);
  await partner.dispose();

  // Every step is in the audit trail, by name
  await admin.getByRole('tab', { name: 'Audit' }).click();
  await expect(admin.getByLabel('Audit trail')).toContainText(/revoked/i);
});
