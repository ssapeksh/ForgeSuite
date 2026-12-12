# ForgeSuite — Web app (`forgesuite-web`)

The React + TypeScript client for the ForgeSuite API. Slice U4 delivered the shell: public Home, sign-in / register / sign-out through Keycloak, the account-status pages and the Dashboard. Slice U5 added **Admin › Registrations** (`/admin/registrations`): approve a new account with an optional position, or reject it with a reason. P4-4 added **Admin › API clients**, P6-4a **Admin › Users**, P6-4b **Admin › Organisation** and P6-5a **Admin › Approval flows** (below). Design decisions: [ADR-014](../docs/adr/ADR-014-spa-authentication-and-tokens.md).

## Stack

All MIT, Apache-2.0 or ISC, versions pinned exactly in `package.json` (`.npmrc`: `save-exact`, `engine-strict`).

| Need                 | Choice                                                                                                                    |
| -------------------- | ------------------------------------------------------------------------------------------------------------------------- |
| Build and dev server | Vite                                                                                                                      |
| UI                   | React 19, TypeScript (strict), MUI (Material UI core)                                                                     |
| Routing              | React Router                                                                                                              |
| Server state         | TanStack Query                                                                                                            |
| Sign-in              | `oidc-client-ts` + `react-oidc-context` (Authorization Code + PKCE)                                                       |
| API client           | `openapi-fetch`, types generated from the API's OpenAPI document by `openapi-typescript`                                  |
| Forms                | React Hook Form + Zod (schemas mirror the API's limits)                                                                   |
| Tables               | MUI X Data Grid (community, MIT), loaded only on the admin page                                                           |
| Icons                | Lucide (`lucide-react`, ISC) behind `src/layout/icons.tsx` ([ADR-022](../docs/adr/ADR-022-ui-iconography-and-theming.md)) |
| Tests                | Vitest, Testing Library, MSW (mock API)                                                                                   |
| Quality              | ESLint (`typescript-eslint` strict, React Hooks), Prettier                                                                |

## Run it

Needs Node.js 22.22+ or 24.x and the backend running. Start the pieces in this order:

```powershell
# 1. Keycloak + Mailpit (any folder; Docker Desktop running)
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.dev.yml up -d

# 2. The API on https://localhost:7181
cd S:\Project\ForgeSuite\backend
dotnet run --project src\ForgeSuite.Api

# 3. The web app on http://localhost:5173
cd S:\Project\ForgeSuite\frontend
npm ci
npm run dev
```

Open http://localhost:5173 and sign in as a demo user (`alice` … `frank`, `admin`; password `ForgeSuite-Demo-1`), or register a new account: the verification email arrives in Mailpit (http://localhost:8025), and the account waits for an admin's approval.

> **Demo users and the seed:** if your database has demo users from before Keycloak (ADR-011), start the API once with `Seed:DemoOrganization=true` **before** signing in as them, so they are re-linked to their Keycloak ids (ISSUE-034).

### Settings

`.env.development` (committed, public values only):

| Variable              | Development value                         | Notes                                                                                                          |
| --------------------- | ----------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| `VITE_API_BASE_URL`   | `https://localhost:7181`                  | The **HTTPS** port. The HTTP port (5181) redirects, and browsers refuse redirected CORS preflights (ISSUE-031) |
| `VITE_OIDC_AUTHORITY` | `http://localhost:8080/realms/forgesuite` | The local Keycloak realm                                                                                       |
| `VITE_OIDC_CLIENT_ID` | `forgesuite-web`                          | Public PKCE client; redirect URIs `http://localhost:5173/*`                                                    |

The dev server must stay on port **5173**: the API's CORS policy and the Keycloak client both allow exactly that origin.

### In the Docker stack ([ADR-020](../docs/adr/ADR-020-gateway-one-origin-security-headers.md))

`frontend/Dockerfile` builds the app with node and serves it from `nginx-unprivileged` (`nginx.conf`: hashed `/assets/*` cached for a year, every other path gets `index.html` uncached). The stack's gateway puts it at **https://localhost:8443**, beside the API and Keycloak on the same origin, so the image is built with `VITE_API_BASE_URL=/` (relative URLs, no CORS) and `VITE_OIDC_AUTHORITY=https://localhost:8443/auth/realms/forgesuite`. These values are fixed at build time (build args in `deploy/docker/compose.yml`). The gateway adds the Content-Security-Policy: no inline scripts, connections to this origin only. How to run it: `backend/README.md` › The whole stack in Docker.

## Scripts

Run from `S:\Project\ForgeSuite\frontend`:

| Command                                                                             | What it does                                                                                                                       |
| ----------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------- |
| `npm run dev`                                                                       | Dev server with hot reload                                                                                                         |
| `npm test`                                                                          | Unit and component tests once (`npm run test:watch` to keep watching)                                                              |
| `npm run lint` · `npm run typecheck` · `npm run format:check` · `npm run check:api` | What CI checks                                                                                                                     |
| `npm run build`                                                                     | Type-check and production build into `dist/`                                                                                       |
| `npm run gen:api`                                                                   | Save the running API's `/openapi/v1.json` as `openapi.json` (the contract snapshot), then regenerate `src/api/schema.d.ts` from it |
| `npm run gen:types`                                                                 | Regenerate `src/api/schema.d.ts` from `openapi.json` only (no API needed)                                                          |
| `npm run check:api`                                                                 | Fail if `schema.d.ts` isn't what `openapi.json` generates                                                                          |

**Run the tests from `S:\Project\ForgeSuite\frontend` with a capital drive letter.** From a shell whose folder reads `s:\…`, Node loads Vitest twice (once per spelling), and every jest-dom matcher fails with "Invalid Chai property" (ISSUE-117).

**After changing an API contract** (a DTO, a route, an enum): run the API, then `npm run gen:api`, and commit `openapi.json` and the regenerated `schema.d.ts` together with the backend change. The compiler then shows every place the web app has to follow. Two checks keep the three in step (ISSUE-041): the backend test `OpenApiDocumentTests.ServedDocument_MatchesTheCommittedSnapshot` fails when the API no longer matches `openapi.json`, and CI's `check:api` fails when `schema.d.ts` no longer matches it.

To save the snapshot without touching your own database, run the API in the `Testing` environment (no seeding, jobs off) and point the script at it:

```powershell
cd S:\Project\ForgeSuite\backend
$env:ASPNETCORE_ENVIRONMENT = "Testing"; $env:ConnectionStrings__ForgeSuite = "Server=(localdb)\MSSQLLocalDB;Database=ForgeSuite_OpenApiOnly;Trusted_Connection=True"
dotnet run --project src\ForgeSuite.Api --no-launch-profile --urls http://localhost:5199
# second terminal
cd S:\Project\ForgeSuite\frontend
node scripts/fetch-openapi.mjs http://localhost:5199/openapi/v1.json; npx prettier --write openapi.json; npm run gen:types
```

## Dashboard (P6-3)

`/dashboard`, the first page after signing in. Every active account sees _Awaiting my approval_, _My requests_ and _My open incidents_ (reported by you, not Resolved or Closed). More tiles follow the roles that act on them: **support and admins** get _Open incidents_ (how many are open, how many overdue, and the most overdue with the deadline each one missed), **inventory operators and admins** _Low stock_ (each product's available quantity against its reorder threshold), and **admins** _Registrations waiting_ and _API usage this month_ (calls, units, rate-limited and server errors across every client, and the five clients closest to their monthly quota, each linking to its Usage tab; `GET /api/usage`).

Each tile asks its own module and loads, fails (with _Try again_) and refreshes on its own, so one slow or broken module never blanks the page. A tile you don't see sends no request. Incident and usage tiles refresh every minute and when the window gets focus; changes you make on the Incidents, Inventory or API client pages refresh the matching tile too.

## Request pages (P6-1)

**Requests** in the top bar, for every active account:

- **All requests** (`/requests`): the requests you may see ([ADR-013](../docs/adr/ADR-013-request-visibility.md): your own, the ones routed to a position you hold, the ones you decided; everything for admins). Views _All I can see_, _Mine_ and _Waiting for me_ (oldest first, no status filter), and a status filter, all in the address. Each row shows who raised it and which position it is waiting for, by name.
- **A request** (`/requests/{id}`): its details, the approval route step by step (position, decision, who, when, comment), a stock request's lines with whether each is reserved yet, and its history by name. Buttons follow what the API allows: _Submit for approval_ for the creator of a draft; _Approve_ (optional comment) and _Reject_ (reason required) for a holder of the current step's position, never the creator. Every command sends the request's version (`If-Match`); if someone else acted first, the dialog closes with a warning and the page reloads.
- **Not enough stock** ([ADR-008](../docs/adr/ADR-008-cross-module-approval-reservation.md)): approving a stock request that can't be held keeps the dialog open with the short lines (requested, available) and a link to the incident it was reported as (`INC-n`). Nothing is reserved and the request stays pending.
- The Dashboard's _My requests_ and _Awaiting my approval_ link to each request and to the matching view.

- **New request** (`/requests/new`) and **Edit** (`/requests/{id}/edit`, the creator of a draft; P6-2): title, description, type (from `GET /api/request-types`), priority, an optional amount and, when you hold more than one position, which one it's raised from. A **stock request** gets a table of lines: product (searched), warehouse, quantity, with a hint of what's available now (a hint, not a promise: approval decides); at most 20, one per product and warehouse. Switching to a type without stock warns that the lines will be removed. _Save draft_ or _Save and submit_ (if the submit is refused, the draft is saved anyway and its page says why). Problems from the server show under the field, or on the line they're about; an edit sends the draft's version, and if someone else changed it meanwhile nothing is overwritten and _Reload_ shows it as it is now.

## Inventory pages (P2-6a)

**Inventory** in the top bar: **Stock** (balances with on hand, reserved and available, plus low stock), **Products** (search), **Warehouses** for every active account. Inventory operators and admins also get **Movements** (the ledger, with date filters), **Transfers** and **Reservations** (each opens with its ledger lines). Paging and filters live in the address (`?page=2&warehouseId=…`), so reload, Back and shared links show the same page. The pages are one lazy chunk with the data grid, downloaded on the first visit to any of them. Changing things (P2-6b):

- **Inventory operators and admins** record stock from **Stock**: _Receive_, _Issue_, _Adjust_ (direction and reason), _Transfer_ and _Reserve_ buttons, or a balance row's menu, which starts from that product in that warehouse. The product field searches the server as you type (2+ characters). In a reservation's dialog they can _Release_ or _Consume_ it while it's Active.
- **Operators and admins** create, edit and deactivate/reactivate products and warehouses (row menus, _New product_ / _New warehouse_). Edits send the row's version (`If-Match`); if someone else saved first, the dialog closes with a warning and the list reloads. SKU, unit and warehouse code can't change after creation.
- Every stock command sends an **`Idempotency-Key`**, one per opened dialog: pressing the button again after a timeout or network error reuses it, so the server never applies the command twice (ADR-005). If the server replays an earlier success you see "This was already recorded". Errors appear on the field they're about (e.g. "Not enough stock: 6 available, 7 requested." under Quantity).

**These dialogs write to whatever database your API uses**, including your SQLEXPRESS in Development.

## Incident pages (P3-3)

**Incidents** in the top bar, for every active account:

- **All incidents** (`/incidents`): what you may see (your own, the ones assigned to you or escalated to your position; everything for support and admins), newest first. Views (_All_, _Reported by me_, _Assigned to me_, _Unassigned_, _Overdue_), status and priority live in the address. Each row has an **SLA badge**: _On track_, _At risk_ (80 % or more of the target's time used, when escalation warns), _Overdue_, _SLA met_ / _missed_, or _No SLA_. **Report an incident** opens a dialog (priority defaults to P3; support can change it).
- **An incident** (`/incidents/{id}`): what it is, who reported it and who has it (by name), both SLA deadlines with time left, the actions you're allowed (support: _Assign_ / _Reassign_, _Triage_, _Escalate_; the assignee: _Start work_, _Resolve_; the reporter or support: _Reopen_, _Close_), and one **timeline** of status changes, assignments, escalations and comments, with a comment box until it's closed. Every action sends the incident's version (`If-Match`); if someone else acted first, the dialog closes with a warning and the page reloads.
- **Escalated to me**: incidents escalated to a position you hold. **Overdue** and **Deadlines coming up** (window 30 min to 24 h) for support agents and admins.

Badges and countdowns tick every 30 seconds; the incident and the queues refetch every minute and when the window gets focus again. The pages are one lazy chunk (about 7 kB gzip), downloaded on the first visit to any of them. **Actions write to whatever database your API uses.**

## Admin › Users (P6-4a)

**Admin › Users** (`/admin/users`, admins only): accounts that have been decided, with tabs _Active_, _Deactivated_ and _All_ (in the address, `?tab=deactivated`); columns name, email, status, primary position and last seen; search and sort in the grid. New registrations stay under **Registrations**. A row opens the user's page (`/admin/users/{id}`):

- **Status:** _Deactivate_ (a reason is required and kept on the account; not offered on your own account) and _Reactivate_. Both send the account's version (`If-Match`); if another admin changed it first, the dialog closes with a warning and the page reloads. Deactivating doesn't disable the Keycloak sign-in (ADR-012). Roles are managed in Keycloak.
- **Positions:** current ones (primary first, since when, assigned by whom) and past ones (ended by whom; "System" for the demo seeder and rows from before P6-4a). _Assign position_ offers active positions they don't hold yet (their first is always primary), _Make primary_, and _End_, which asks which remaining position becomes primary when you end the primary one. Two admins promoting different positions of one person at the same moment: one wins, the other sees a warning and the page as it is now.

## Admin › Organisation (P6-4b)

**Admin › Organisation** (`/admin/organisation`, admins only): the department tree on the left (a real ARIA tree: arrow keys move, ArrowLeft/ArrowRight collapse and expand, Enter selects; inactive departments stay in it, greyed and marked _Inactive_) and the selected department on the right, kept in the address (`?department=12`):

- **The department:** code, path (`Finance › Payables`), parent, status, who created it and who changed it last. _Edit_ renames or moves it (the parent picker leaves out the department itself and its own sub-departments), _New sub-department_, _Deactivate_ / _Reactivate_. _New department_ (top level) is above the tree.
- **Its positions:** title, rank, reports to, held by (each holder links to their page in Admin › Users; "Vacant" otherwise), status. _Edit_ changes title, rank, department and reports to (positions that report to this one aren't offered, since that would make a loop), _Deactivate_ / _Reactivate_, _New position_.
- Every edit sends the version it was made on (`If-Match`): if another admin saved first, the dialog closes with a warning and the page shows the current state. Rules the API enforces (a department with positions or sub-departments, a position someone holds, an inactive parent) stay in the dialog, saying what to do first.

## Admin › Approval flows (P6-5a)

**Admin › Approval flows** (`/admin/approval-flows`, admins only): every flow's current version with its key, number of steps, version, status (_Default_, _Active_ / _Inactive_) and who saved it. A flow's page (`/admin/approval-flows/{key}`) describes each step in words ("One level up the reporting line", "Head of Finance (Finance), wherever it sits", "The first position up the reporting line with rank 30 or more") and lists every version with who saved it and its steps. _Deactivate_ / _Reactivate_ (the default flow can't be deactivated; a flow that rules still use can't either, and the dialog says so).

_New flow_ and _Edit_ (`…/new`, `…/{key}/edit`) open the step editor: key (new flows only), name, and up to 10 steps, each with a name, an approver kind and that kind's one setting (levels up, a minimum rank, or a position). Steps can be added, moved up or down and removed. Saving an edit adds the next version on top of the one shown (`If-Match`); if another admin saved first, nothing is saved, your form stays as it is, and _Reload_ shows their version. Problems the server finds (an inactive position, a key already used) appear on the field or step they're about.

**Rules** (the _Rules_ tab, `/admin/approval-flows?tab=rules`, P6-5b): the rules that pick a flow for each request, in the order they're tried (first match wins; no match → the default flow), each with its conditions in words ("Finance and below · STOCK · 50,000 INR or more"), its flow, status and who changed it last. A rule that an earlier active rule always beats is marked **Never used**, naming the rule that wins instead (advisory: it can still be saved). _New rule_ (its order starts after the last active rule) and _Edit_ (name, order, flow, and the conditions: department and everything below it, request type, an amount band "from … under …", priority; empty means "any"), _Deactivate_ / _Reactivate_. An order another active rule has, or an inactive flow or department, is reported on that field or in the dialog.

## Admin › API clients (P4-4)

The **Admin** menu (admins only; its badge counts waiting registrations) has _Registrations_, _Users_, _Organisation_, _Approval flows_ and **API clients**:

- **API clients** (`/admin/api-clients`): every application allowed to call the external API, with owner, plan, scopes and status. **Register client** asks for a name, contact email, owner (an Active user, you by default) and plan (Free by default), then opens the new client.
- **A client** (`/admin/api-clients/{id}`), in tabs kept in the address (`?tab=keys`):
    - _Overview_: details (**Edit details**), **Deactivate** / **Reactivate** (all its keys stop or work again at once), **scopes** as a checklist with **Save scopes**, and **Change plan** (it says the new limit and quota first).
    - _Keys_: by id and hint, with status, expiry and last use. **Issue key** and **Rotate** (grace period, default 24 h) show the new key **once**: copy it, tick _I have stored this key somewhere safe_, then close. Escape and clicking outside don't close it, and the key is gone from the page and the app's caches afterwards. **Revoke** (optional reason) stops a key at once.
    - _Usage_: this month against the quota, then 7, 30 or 90 days by day (with 429s separately) and the busiest routes. Calls appear a few seconds after they're made; the tab refreshes every minute.
    - _Audit_: every admin action on the client and its keys, with who, when and the correlation id.

Every change sends the client's version (`If-Match`); if another admin changed it first, you get a warning and the page reloads. The pages are one lazy chunk (about 9 kB gzip). **Actions write to whatever database your API uses.**

## Accessibility (P6-6)

- **Automated:** `src/test/axe.ts` runs axe-core (WCAG 2.0–2.2 A/AA rules) on 45 page and dialog states inside the feature tests (`await expectNoAxeViolations()`); a failure lists the rule, its impact and the element. Colour contrast is off there (jsdom can't render).
- **Built in:** every page has its own title (`handle.title` on its route in `app/routes.tsx`; detail pages name themselves with `usePageTitle`); after a change of page, focus moves to the page (`main`), so screen readers announce it; tabs and filters don't move focus; _Skip to content_ is the first Tab stop. Menus open on their first item, dialogs take focus and give it back when they close, the department tree is an ARIA tree. Tests: `src/app/accessibility.test.tsx`.
- **By hand, once per release** (what jsdom can't show): keyboard only through a request and Admin › Organisation with a visible focus ring everywhere; zoom 200 %; a 360 px wide window; Lighthouse › Accessibility for contrast. The list and the last review: [Phase 6 review](../docs/gates/Phase-6-Web-App.md) §4.

## Icons (UI-1, [ADR-022](../docs/adr/ADR-022-ui-iconography-and-theming.md))

- Import icons from `src/layout/icons.tsx`, never from `lucide-react` directly. Add a new glyph there under an app name that says what it means (`RotateKeyIcon`), not what it shows.
- Icons take Material-style props: `fontSize="small"`, `color="success"` (palette names follow light and dark), `titleAccess`.
- An icon is decorative (`aria-hidden`) unless it has `titleAccess`. An icon-only button needs an `aria-label`, plus a tooltip for sighted users.
- MUI's own icons (alerts, grid, tree, select, chip) are set once in `app/theme.tsx`.

## Themes (UI-2, [ADR-022](../docs/adr/ADR-022-ui-iconography-and-theming.md))

- **Light, Dark or Match system** from the top bar's theme button. The choice is kept in this browser (`localStorage['mui-mode']`); until someone chooses, the app follows the operating system, live.
- The active scheme is the `data-mui-color-scheme` attribute on `<html>`. `public/color-scheme-init.js` sets it before the first paint (no white flash in dark mode). It is a file, not an inline script, because the CSP allows only `script-src 'self'`. If you rename the attribute or the storage key in `app/theme.tsx`, change the script too; `layout/themeMode.test.tsx` fails until you do.
- Colours: use palette tokens (`primary.main`, `text.secondary`, `background.paper`, `divider`), never hex values in components, so both schemes work. New colours go in `app/theme.tsx` with their contrast noted (4.5:1 for text). The end-to-end accessibility suite checks every page in both schemes, contrast included.
- Style that differs only in dark mode: `theme.applyStyles('dark', { … })` (see `MuiAppBar` in the theme), not `palette.mode` checks.

## Layout

```
src/
  app/        App (providers), routes, theme, TanStack Query client
  auth/       OIDC settings, useMe (GET /api/users/me), AccountGate, AccountStatusRoute, RequireRole, sign-out
  api/        schema.d.ts (generated), typed client (bearer token, ETag / If-Match), ProblemDetails → messages
  layout/     AppShell (top bar, user menu, skip link), loading and error panels, icons (the only lucide-react import),
              ThemeModeToggle
  features/   home/, dashboard/, account/ (awaiting approval, account closed), admin/registrations/, inventory/ (stock,
              catalog and history pages, URL paging), Forbidden and NotFound pages
  test/       MSW server and fixtures, renderApp (real routes with a fake sign-in); setup fails a test on an
              unmocked request or any console.error / console.warn (ISSUE-037)
```
