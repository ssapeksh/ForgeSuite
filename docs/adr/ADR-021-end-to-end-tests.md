# ADR-021: End-to-end tests with Playwright against the Docker stack

- **Status:** Accepted
- **Date:** 2026-11-19
- **Context slice:** Phase 7 · P7-3 (`feature/e2e-tests`), at the user's request "automation testing for the whole project, from login to all transactions"
- **Relates to:** [ADR-019](ADR-019-containers-migrations-demo-environment.md) and [ADR-020](ADR-020-gateway-one-origin-security-headers.md) (the stack), [ADR-014](ADR-014-spa-authentication-and-tokens.md) (tokens in sessionStorage), the Phase 6 review (§5: no browser tests, contrast unchecked)

## Context

Before this slice ForgeSuite had:
- 682 backend tests (unit, integration on a real SQL Server, architecture);
- 184 frontend component tests in jsdom against a **fake** API (MSW);
- smoke scripts.

Nothing drove a real browser through Keycloak's login page into the real API and database, and colour contrast was checked by hand. The Phase 6 review listed both as Phase 7 work.

## Decision

1. **Playwright** (`@playwright/test` 1.64.1, Apache-2.0) in a top-level `e2e/` package, with its own lockfile, so the web app's dependencies don't change. `@axe-core/playwright` 4.14.0 (MPL-2.0, like axe-core) for accessibility. `playwright-core` is pinned beside them, so axe's peer dependency doesn't pull in a newer, untested copy.
2. **Target: the Docker stack through its gateway** (`https://localhost:8443`): the production build of the web app, real Keycloak, the real API, a throwaway SQL Server. Never the developer's database: sign-ins create accounts (ISSUE-034).
3. **Browser:** the installed Microsoft Edge locally (no download; it trusts the exported development certificate, so the certificate is checked for real), Playwright's Chromium in CI (with a throwaway certificate it can't trust, `E2E_IGNORE_HTTPS_ERRORS=1`).
4. **People, not tokens:** `as('alice')` signs in through Keycloak's own form in a browser context of its own. A context per person matters because Keycloak's SSO cookie would otherwise sign the second person in as the first. Tokens live in sessionStorage (ADR-014), which Playwright's saved state doesn't carry, so each test signs in (about a second).
5. **Journeys by persona** (10 specs, 30 tests): sign-in and roles, registration with the Mailpit email, requests, stock requests across modules, inventory, incidents, organisation and users, approval flows, API keys, accessibility. Each step is done by the person who would really do it.
6. **Re-runnable on one stack:** names carry a per-run id. A test that changes shared demo state (a deactivated account, an active rule) restores it in `finally`. One worker, files in order.
7. **Locators the way people find things:** roles, labels and visible text. A control that can't be found that way is usually an accessibility bug.
8. **CI:** a third job `e2e`, after `backend` and `frontend`:
   - generate secrets and a certificate for the run;
   - build all four images (decision 11a: built, not pushed);
   - start the stack and run the suite;
   - on failure, upload the report, traces and the stack's logs;
   - always `down -v`.
9. **`e2e/run-all.ps1`** runs every automated check (backend, frontend, stack, end-to-end) with one summary.

## Consequences

- **Found on its first runs**, all fixed in the slice:
  - **Accessibility** (ISSUE-108): MUI's warning colour failed text contrast (3.1:1) on chips in Dashboard, Requests and Incidents. The light theme now uses `#b45309` (5.0:1). The Admin menu button's aria-label didn't contain its visible text (WCAG 2.5.3); the name now comes from the content.
  - **Stale Home page copy** (ISSUE-107): StockPilot and IncidentHub were "coming later", and DevGate was missing.
- **Proven to bite:** three product bugs planted one at a time were each caught by the journey that should catch them: a hidden Approve button, a stock command sending the wrong quantity, a request edit with a stale If-Match.
- **Stable:** three consecutive full runs on the same stack, 30/30 each, about 1.7 minutes.
- **Cost:** CI gains a job of roughly 10–15 minutes (image builds dominate).
- **Not covered:** cross-browser (Firefox/WebKit), mobile viewports, visual regression. All are possible later with the same suite (`projects` in the config).

## Alternatives considered

| Option | Why not |
|---|---|
| Cypress | Single-tab model and one origin per test; ForgeSuite's journeys cross into Keycloak and use several people at once. Playwright handles both natively |
| Selenium / WebDriver | More plumbing (waits, drivers) for the same coverage |
| API-level journeys only (extend the smoke scripts) | Fast, but no real sign-in page, no rendering, no accessibility, and the UI's own logic (which buttons show, what a refusal looks like) untested |
| Run against `npm run dev` + the dev API | Not the production build; writes to the developer's database |
| Saved login state per persona (`storageState`) | The app keeps tokens in sessionStorage, which storageState doesn't save; signing in each time is also part of what's tested |
