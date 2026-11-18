import AxeBuilder from '@axe-core/playwright';
import type { Page } from '@playwright/test';
import { expect, test } from '../support/fixtures';

// WCAG 2.x A/AA checks in a real browser (P6-6 ran axe in jsdom, which can't see colour contrast or layout).
// Same rules as the component tests (frontend/src/test/axe.ts), now including colour-contrast.

const wcag = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

async function violations(page: Page) {
  // Let data-driven content (grids, tiles) settle first: axe checks what is on screen
  await page.waitForLoadState('networkidle');
  const result = await new AxeBuilder({ page }).withTags(wcag).analyze();
  return result.violations.map((v) => `${v.id} (${v.impact}): ${v.nodes.length} × ${v.nodes[0]?.target.join(' ')}`);
}

test('the public home page has no WCAG A/AA violations', async ({ page }) => {
  await page.goto('/');
  expect(await violations(page)).toEqual([]);
});

for (const [name, path] of [
  ['Dashboard', '/dashboard'],
  ['Requests', '/requests'],
  ['New request', '/requests/new'],
  ['Stock', '/inventory/stock'],
  ['Incidents', '/incidents'],
] as const) {
  test(`${name} (alice) has no WCAG A/AA violations, colour contrast included`, async ({ as }) => {
    const alice = await as('alice');
    await alice.goto(path);
    expect(await violations(alice)).toEqual([]);
  });
}

for (const [name, path] of [
  ['Admin › Users', '/admin/users'],
  ['Admin › Organisation', '/admin/organisation'],
  ['Admin › API clients', '/admin/api-clients'],
] as const) {
  test(`${name} has no WCAG A/AA violations, colour contrast included`, async ({ as }) => {
    const admin = await as('admin');
    await admin.goto(path);
    expect(await violations(admin)).toEqual([]);
  });
}
