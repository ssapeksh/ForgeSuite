import { expect, type Page } from '@playwright/test';
import { DemoPassword, Personas, type Persona } from './personas';

/**
 * Signs in the way a person does: Home → "Sign in" → Keycloak's own login page → back in the app.
 * Every test signs in afresh: the app keeps its tokens in sessionStorage (ADR-014), which a saved browser state
 * doesn't carry over.
 */
export async function signInAs(page: Page, persona: Persona): Promise<void> {
  await page.goto('/');
  // Home has the button twice (header and page); the page's own is the main call to action.
  await page.getByRole('main').getByRole('button', { name: 'Sign in' }).click();
  await submitKeycloakLogin(page, Personas[persona].username, DemoPassword);
  await expect(page).toHaveURL(/\/dashboard$/);
}

/** Fills Keycloak's login form (its own markup: #username, #password, #kc-login). */
export async function submitKeycloakLogin(page: Page, username: string, password: string): Promise<void> {
  await expect(page).toHaveURL(/\/auth\/realms\/forgesuite\//);
  await page.locator('#username').fill(username);
  await page.locator('#password').fill(password);
  await page.locator('#kc-login').click();
}
