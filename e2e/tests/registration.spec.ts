import type { Browser, Page } from '@playwright/test';
import { choose, expect, runId, test } from '../support/fixtures';
import { linkFromEmail } from '../support/mailpit';

// Self-registration with approval (ADR-011, ADR-012): Keycloak's own registration and email verification (Mailpit),
// then ForgeSuite's gate: Pending until an admin approves (with a position) or rejects.

async function register(browser: Browser, baseURL: string | undefined, ignoreHTTPSErrors: boolean, who: string): Promise<{ page: Page; first: string; name: string; email: string }> {
  const context = await browser.newContext({ baseURL, ignoreHTTPSErrors });
  const page = await context.newPage();
  const first = who;
  const last = `E2e${runId}`;
  const email = `${who.toLowerCase()}.${runId.toLowerCase()}@example.test`;

  await page.goto('/');
  await page.getByRole('main').getByRole('button', { name: 'Register' }).click();
  await expect(page).toHaveURL(/\/auth\/realms\/forgesuite\//);
  await page.locator('#firstName').fill(first);
  await page.locator('#lastName').fill(last);
  await page.locator('#email').fill(email);
  await page.locator('#username').fill(`${who.toLowerCase()}-${runId.toLowerCase()}`);
  await page.getByRole('button', { name: 'Register' }).click();

  // Keycloak asks for email verification; the link arrives in Mailpit
  await expect(page.getByText(/verify your email/i).first()).toBeVisible();
  await page.goto(await linkFromEmail(email));

  // This realm's registration has no password field: Keycloak asks for one after the email is verified
  await expect(page.getByRole('heading', { name: 'Update password' })).toBeVisible();
  await page.getByLabel('New Password').fill('E2e-Register-1!');
  await page.getByLabel('Confirm password').fill('E2e-Register-1!');
  await page.getByRole('button', { name: 'Submit' }).click();
  return { page, first, name: `${first} ${last}`, email };
}

test('a newcomer registers, verifies their email, waits for approval, and gets in once an admin approves', async ({ as, browser, baseURL, ignoreHTTPSErrors }) => {
  const newcomer = await register(browser, baseURL, ignoreHTTPSErrors ?? false, 'Nina');
  await expect(newcomer.page).toHaveURL(/\/account\/pending$/);
  await expect(newcomer.page.getByRole('heading', { level: 1 })).toContainText(/awaiting approval/i);

  const admin = await as('admin');
  await admin.goto('/admin/registrations');
  const pending = admin.getByRole('grid', { name: 'Pending registrations' });
  await pending.getByRole('row').filter({ hasText: newcomer.name }).getByRole('button', { name: `Approve ${newcomer.name}` }).click();
  const approve = admin.getByRole('dialog');
  await choose(admin, 'Position (optional)', /Infra Engineer/);
  await approve.getByRole('button', { name: 'Approve' }).click();
  await expect(approve).toBeHidden();
  await expect(pending).not.toContainText(newcomer.name);

  await newcomer.page.getByRole('button', { name: 'Check again' }).click();
  await expect(newcomer.page).toHaveURL(/\/dashboard$/);
  await expect(newcomer.page.getByRole('heading', { level: 1 })).toContainText(newcomer.first);
  await newcomer.page.context().close();
});

test('a rejected registration ends on the "account closed" page', async ({ as, browser, baseURL, ignoreHTTPSErrors }) => {
  const newcomer = await register(browser, baseURL, ignoreHTTPSErrors ?? false, 'Otto');
  await expect(newcomer.page).toHaveURL(/\/account\/pending$/);

  const admin = await as('admin');
  await admin.goto('/admin/registrations');
  await admin.getByRole('grid', { name: 'Pending registrations' }).getByRole('button', { name: `Reject ${newcomer.name}` }).click();
  const reject = admin.getByRole('dialog');
  await reject.getByLabel('Reason').fill('Not an employee.');
  await reject.getByRole('button', { name: 'Reject' }).click();
  await expect(admin.getByRole('grid', { name: 'Pending registrations' })).not.toContainText(newcomer.name);

  await newcomer.page.getByRole('button', { name: 'Check again' }).click();
  await expect(newcomer.page).toHaveURL(/\/account\/closed$/);
  await newcomer.page.context().close();
});
