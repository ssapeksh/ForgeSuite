import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import { expect, test } from '../support/fixtures';

// WCAG 2.x A/AA checks in a real browser (P6-6 ran axe in jsdom, which can't see colour contrast or layout).
// Same rules as the component tests (frontend/src/test/axe.ts), now including colour-contrast.
// Every page in both colour schemes (UI-2, ADR-022): the dark palette has its own contrast to keep.

const wcag = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];
const schemes = ['light', 'dark'] as const;
type Scheme = (typeof schemes)[number];

/** As if the operating system preferred this scheme (nothing saved, so the app follows it); waits until it's applied. */
async function useScheme(page: Page, scheme: Scheme) {
  await page.emulateMedia({ colorScheme: scheme });
  await expect(page.locator('html')).toHaveAttribute('data-mui-color-scheme', scheme);
}

async function violations(page: Page) {
  // Let data-driven content (grids, tiles) settle first: axe checks what is on screen
  await page.waitForLoadState('networkidle');
  const result = await new AxeBuilder({ page }).withTags(wcag).analyze();
  return result.violations.map((v) => `${v.id} (${v.impact}): ${v.nodes.length} × ${v.nodes[0]?.target.join(' ')}`);
}

/** The light run keeps the names the suite always had; the dark run says so. */
const named = (title: string, scheme: Scheme) => (scheme === 'light' ? title : `${title} [dark]`);

for (const scheme of schemes) {
  test(named('the public home page has no WCAG A/AA violations', scheme), async ({ page }) => {
    await page.goto('/');
    await useScheme(page, scheme);
    expect(await violations(page)).toEqual([]);
  });

  for (const [name, path] of [
    ['Dashboard', '/dashboard'],
    ['Requests', '/requests'],
    ['New request', '/requests/new'],
    ['Stock', '/inventory/stock'],
    ['Incidents', '/incidents'],
  ] as const) {
    test(named(`${name} (alice) has no WCAG A/AA violations, colour contrast included`, scheme), async ({ as }) => {
      const alice = await as('alice');
      await alice.goto(path);
      await useScheme(alice, scheme);
      expect(await violations(alice)).toEqual([]);
    });
  }

  for (const [name, path] of [
    ['Admin › Users', '/admin/users'],
    ['Admin › Organisation', '/admin/organisation'],
    ['Admin › API clients', '/admin/api-clients'],
  ] as const) {
    test(named(`${name} has no WCAG A/AA violations, colour contrast included`, scheme), async ({ as }) => {
      const admin = await as('admin');
      await admin.goto(path);
      await useScheme(admin, scheme);
      expect(await violations(admin)).toEqual([]);
    });
  }
}
