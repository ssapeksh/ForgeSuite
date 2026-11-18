import { defineConfig, devices } from '@playwright/test';

/**
 * Not a test run: `npm run screenshots` seeds a little realistic data into a FRESH stack and saves the README's
 * screenshots to docs/screenshots (P7-4). Same browser and address rules as playwright.config.ts.
 */
const baseURL = process.env.E2E_BASE_URL ?? 'https://localhost:8443';
const channel = process.env.E2E_BROWSER_CHANNEL ?? (process.env.CI ? undefined : 'msedge');

export default defineConfig({
  testDir: './screenshots',
  workers: 1,
  timeout: 180_000,
  expect: { timeout: 15_000 },
  reporter: [['list']],
  use: {
    baseURL,
    ignoreHTTPSErrors: process.env.E2E_IGNORE_HTTPS_ERRORS === '1',
    viewport: { width: 1366, height: 860 },
    colorScheme: 'light',
    locale: 'en-GB',
    timezoneId: 'Asia/Kolkata',
  },
  projects: [{ name: 'screenshots', use: { ...devices['Desktop Chrome'], viewport: { width: 1366, height: 860 }, channel } }],
});
