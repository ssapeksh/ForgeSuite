import { signInAs, submitKeycloakLogin } from '../support/auth';
import { expect, test } from '../support/fixtures';
import type { Persona } from '../support/personas';

// Sign-in through Keycloak's own page (ADR-011, ADR-014), and what each kind of person then sees (P6-3 tiles by role).

const tiles: Record<'alice' | 'grace' | 'ivan' | 'admin', { welcome: string; has: string[]; hasNot: string[] }> = {
  alice: { welcome: 'Alice (Infra Engineer)', has: ['My requests', 'Awaiting my approval', 'My open incidents'], hasNot: ['Low stock', 'Open incidents', 'API usage this month'] },
  grace: { welcome: 'Grace (Warehouse Operator)', has: ['Low stock'], hasNot: ['Open incidents', 'API usage this month'] },
  ivan: { welcome: 'Ivan (Support Lead)', has: ['Open incidents'], hasNot: ['Low stock', 'API usage this month'] },
  admin: { welcome: 'Admin', has: ['Low stock', 'Open incidents', 'Registrations waiting', 'API usage this month'], hasNot: [] },
};

for (const [persona, expected] of Object.entries(tiles)) {
  test(`${persona} signs in through Keycloak and gets the Dashboard for their role`, async ({ page }) => {
    await signInAs(page, persona as Persona);

    await expect(page).toHaveTitle('Dashboard · ForgeSuite');
    await expect(page.getByRole('heading', { level: 1 })).toContainText(`Welcome, ${expected.welcome}`);
    for (const tile of expected.has) await expect(page.getByRole('region', { name: tile, exact: true })).toBeVisible();
    for (const tile of expected.hasNot) await expect(page.getByRole('region', { name: tile, exact: true })).toHaveCount(0);
    await expect(page.getByRole('button', { name: /^Admin/ })).toHaveCount(persona === 'admin' ? 1 : 0);
  });
}

test('a wrong password stays on Keycloak with an error, and never reaches the app', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
  await submitKeycloakLogin(page, 'alice', 'not-the-password');

  await expect(page).toHaveURL(/\/auth\/realms\/forgesuite\//);
  await expect(page.getByText(/invalid username or password/i)).toBeVisible();
});

test('the home page describes every module, and signed-out visitors of a private page are sent there', async ({ page }) => {
  await page.goto('/');
  const modules = page.getByRole('region', { name: 'Modules' });
  for (const name of ['FlowForge', 'StockPilot', 'IncidentHub', 'DevGate']) await expect(modules).toContainText(name);
  await expect(modules).not.toContainText('coming later'); // ISSUE-107: the copy predated Phases 2–4

  await page.goto('/requests');
  await expect(page.getByRole('main').getByRole('button', { name: 'Sign in' })).toBeVisible();
});

test('signing out ends the session: the app and Keycloak both forget the person', async ({ page }) => {
  await signInAs(page, 'alice');
  await page.getByRole('button', { name: /^Account menu/ }).click();
  await page.getByRole('menuitem', { name: /sign out/i }).click();
  await expect(page.getByRole('main').getByRole('button', { name: 'Sign in' })).toBeVisible();

  // Signing in again asks for the password: Keycloak's session is gone too
  await page.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
  await expect(page.locator('#password')).toBeVisible();
});
