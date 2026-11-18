# Phase 6 review · ForgeSuite Web

> **Question:** does the web app cover the scope's screens and frontend conventions ([Project Scope §8](../ForgeSuite_Project_Scope.md), [Implementation Plan](../ForgeSuite_Implementation_Plan.md) Phase 6: "loading, empty, error states; responsive + accessibility basics")?
> **Reviewed:** 2026-11-18, on `feature/web-accessibility` (P6-6), after P6-1 … P6-5b.
> **Verdict:** **passes once CI is green and the manual checklist (§4) has been run once.** Every screen in the scope exists; the conventions are met; what jsdom can't check is on a short manual list.

## 1. Screens (scope §8)

| Scope | Delivered | Evidence (tests) |
|---|---|---|
| **Dashboard:** pending approvals, inventory alerts, open/overdue incidents, API usage summary | U4, P6-3: tiles by role, each loading and failing on its own; `GET /api/usage` (ISSUE-080) | `dashboard.test.tsx`, `routing.test.tsx` |
| **Requests:** paginated list, create/edit, details/timeline, submit/approve/reject by permission | P6-1 (list with server paging and views in the URL, detail with route, lines and history, decisions with If-Match, shortage table), P6-2 (form with stock lines) | `requests.test.tsx`, `requestForm.test.tsx` |
| **Inventory:** products, warehouses, balances, receive/issue/transfer/reserve, movement history | P2-6a (read screens), P2-6b (commands with Idempotency-Key, catalog edits) | `inventory.test.tsx`, `actions.test.tsx` |
| **Incidents:** filterable list, details, assignment, status, SLA indicators, history, escalation timeline | P3-3 (list and queues, SLA badges with a ticking clock, actions, one merged timeline) | `incidents.test.tsx`, `logic.test.ts` |
| **API Clients:** registration, key lifecycle, scopes, usage summaries, rate-limit status | P4-4 (clients, keys shown once, rotate/revoke, scopes, plan and its limit, usage, audit) | `apiClients.test.tsx` |
| **Administration** (navigation) | U5 Registrations, P6-4a Users, P6-4b Organisation, P6-5a/b Approval flows and rules | `registrations.test.tsx`, `users.test.tsx`, `organisation.test.tsx`, `flows.test.tsx`, `rules.test.tsx` |

## 2. Conventions (scope §8)

| Convention | How | Evidence |
|---|---|---|
| TypeScript types for API contracts | Generated from the committed `openapi.json`; backend snapshot test + CI `check:api` keep the three in step (ISSUE-041) | `OpenApiDocumentTests`, CI |
| HTTP calls in a dedicated layer | `api/client.ts` (typed client), one `queries.ts` per feature (TanStack Query) | — |
| Loading, empty, success, error states | Every list and tile: skeleton or `PageLoading`, a sentence when empty, a snackbar on success, `ErrorPanel` with *Try again* | The feature tests name each state |
| No frontend-only business rules | The UI hides what the API would refuse and explains it; the API decides (role gates, ADR-013 visibility, If-Match, rule checks). Pickers that avoid loops are conveniences: the server checks again | `AdminAccessTests`, every 403/409 test |
| Shared UI apart from features | `layout/` (shell, error panel, loading, page titles), `test/` fixtures; features in `features/<module>/` | — |
| Responsive layout | MUI's responsive grid and stacks; data grids scroll; plain tables scroll inside a `TableContainer` (P6-6) | Manual check (§4) |
| Basic accessibility | P6-6: axe (WCAG 2.0–2.2 A/AA rules) on 45 page and dialog states; a title per page (WCAG 2.4.2); focus moves to the page after navigation; skip link; keyboard contract for menus, dialogs and the department tree | `test/axe.ts`, `accessibility.test.tsx`, `organisation.test.tsx` (tree keys) |
| Frontend tests after backend rules | 184 frontend tests (Vitest + Testing Library + MSW), each new one red-proved; 657 backend tests first | CI |

## 3. What axe found (P6-6)

The first run over 45 states found **one WCAG violation in the product**: the Dashboard tiles' loading skeleton put `aria-label` on a plain `span` (`aria-prohibited-attr`, serious). It's now a named `progressbar`. Everything else was test-harness noise (axe running outside `act()`), fixed in the helper. Planted defects (an icon button without a name, the skeleton bug back) are reported with the rule and the element, so the check is proven to bite.

## 4. Manual checklist (what jsdom can't show)

Run once in a real browser (Keycloak, the API, `npm run dev`; frontend README › Accessibility):

- [ ] **Keyboard only:** sign in, open a request, approve it, open Admin › Organisation and move through the tree, without the mouse. A focus ring is visible on every stop.
- [ ] **Zoom 200 %** (Ctrl +): nothing is cut off; tables scroll in their own box.
- [ ] **Phone width** (DevTools, 360 px): menus, dialogs and tables are usable.
- [ ] **Contrast:** DevTools › Lighthouse › Accessibility on the Dashboard and one admin page (axe's colour-contrast rule needs real rendering).

## 5. Known gaps (recorded, not blocking)

| Gap | Why it's acceptable now | When |
|---|---|---|
| No end-to-end browser tests (Playwright) | **Closed in P7-3** ([ADR-021](../adr/ADR-021-end-to-end-tests.md)): 30 journeys against the Docker stack, in CI | — |
| Tokens in `sessionStorage`, no BFF | ADR-014 decision 2a; **CSP added at the gateway in P7-2** (ADR-014 amendment 1) | BFF before real data |
| First download ~306 kB gzip (MUI + vendor) | Cached across visits; every feature page is a lazy chunk (ISSUE-073) | If a public page needs a budget |
| Colour contrast checked by hand, not in CI | **Closed in P7-3**: axe in a real browser found and the slice fixed two real problems (warning chips at 3.1:1; the Admin button's name, WCAG 2.5.3) | — |
