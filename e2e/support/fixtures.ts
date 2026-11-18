import { test as base, expect, type BrowserContext, type Page } from '@playwright/test';
import { signInAs } from './auth';
import type { Persona } from './personas';

/**
 * `as(persona)`: a page signed in as that person, in a browser context of its own. Separate contexts matter: Keycloak's
 * single-sign-on cookie would otherwise sign the second person in as the first. Closed after the test.
 */
export const test = base.extend<{ as: (persona: Persona) => Promise<Page> }>({
  as: async ({ browser, baseURL, ignoreHTTPSErrors }, use) => {
    const contexts: BrowserContext[] = [];
    await use(async (persona) => {
      const context = await browser.newContext({ baseURL, ignoreHTTPSErrors });
      contexts.push(context);
      const page = await context.newPage();
      await signInAs(page, persona);
      return page;
    });
    for (const context of contexts) await context.close();
  },
});

export { expect };

/** This run's suffix (base 36 of the clock): names stay unique when the suite runs again on the same stack. */
export const runId = Date.now().toString(36).slice(-6).toUpperCase();

export const unique = (text: string) => `${text} ${runId}`;

/** Picks an option in an MUI select (a combobox that opens a listbox). */
export async function choose(page: Page, label: string | RegExp, option: string | RegExp): Promise<void> {
  await page.getByRole('combobox', { name: label }).click();
  await page.getByRole('option', { name: option }).click();
}

/** The snackbar / alert that confirms or explains the last action. */
export const notice = (page: Page) => page.getByRole('alert').last();
