import { defineConfig, devices } from '@playwright/test';

/**
 * End-to-end tests against the Docker stack (deploy/docker/compose.yml), through its gateway (ADR-020).
 *
 * Locally: the installed Microsoft Edge, which trusts your exported development certificate.
 * CI (.github/workflows/ci.yml): Playwright's Chromium, with a throwaway certificate it can't trust (E2E_IGNORE_HTTPS_ERRORS=1).
 */
const baseURL = process.env.E2E_BASE_URL ?? 'https://localhost:8443';
const channel = process.env.E2E_BROWSER_CHANNEL ?? (process.env.CI ? undefined : 'msedge');

export default defineConfig({
  testDir: './tests',
  // One database behind every test, and some journeys read what earlier steps wrote: one worker, files in order.
  fullyParallel: false,
  workers: 1,
  retries: 0,
  timeout: 90_000,
  expect: { timeout: 15_000 },
  globalSetup: './global-setup.ts',
  reporter: [['list'], ['html', { open: 'never' }]],
  use: {
    baseURL,
    ignoreHTTPSErrors: process.env.E2E_IGNORE_HTTPS_ERRORS === '1',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
  },
  projects: [{ name: 'browser', use: { ...devices['Desktop Chrome'], channel } }],
});
