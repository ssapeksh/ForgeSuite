# ForgeSuite — End-to-end tests

A real browser signs in through Keycloak's own login page and works through every module of the **Docker stack** (`deploy/docker/compose.yml`, behind its gateway at `https://localhost:8443`): requests and approvals, stock, incidents, the admin areas and API keys. It also runs accessibility checks in a real browser. Decisions: [ADR-021](../docs/adr/ADR-021-end-to-end-tests.md).

Never run it against your development database: every sign-in writes (accounts are created on first use), and the tests create products, requests, incidents and clients.

## Run

```powershell
# the stack must be up (backend/README.md › The whole stack in Docker)
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml up -d --build

cd S:\Project\ForgeSuite\e2e
npm ci                    # Playwright itself; no browser download (the tests use your installed Microsoft Edge)
npx playwright test       # about 2 minutes; one worker, the files in order
npx playwright show-report
```

Everything at once (backend, frontend, stack, end-to-end), with one summary:

```powershell
powershell -ExecutionPolicy Bypass -File S:\Project\ForgeSuite\e2e\run-all.ps1
```

The README's screenshots come from a separate, non-test run that seeds a small realistic story into a **fresh** stack and saves `docs/screenshots/*.png`:

```powershell
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml down -v
docker compose -f S:\Project\ForgeSuite\deploy\docker\compose.yml up -d --build
cd S:\Project\ForgeSuite\e2e
npm run screenshots
```

| Setting | Default | Use |
|---|---|---|
| `E2E_BASE_URL` | `https://localhost:8443` | Another stack address |
| `E2E_BROWSER_CHANNEL` | `msedge` locally, Playwright's Chromium in CI | e.g. `chrome` |
| `E2E_IGNORE_HTTPS_ERRORS` | off | `1` when the certificate isn't trusted (CI) |
| `E2E_MAILPIT_URL` | `http://localhost:8125` | Where Keycloak's emails land |

## What's covered

| Spec | Journey |
|---|---|
| `auth` | Sign-in per role and the Dashboard each gets; wrong password; private page when signed out; sign-out ends the Keycloak session too; the Home page lists every module |
| `registration` | Register on Keycloak → verify through the Mailpit email → set a password → "awaiting approval" → admin approves with a position → Dashboard; a rejected one ends on "account closed" |
| `requests` | Draft, edit, submit; the manager approves with a comment; a rejection needs a reason; the timeline names people; list views and status in the address |
| `stock-requests` | A stock request's approval reserves its lines; a shortage blocks it, shows the short line and opens an incident |
| `inventory` | One product's life: create, receive, an over-issue refused, issue, adjust, transfer, reserve, consume, release, the ledger; edit, deactivate, reactivate |
| `incidents` | Report → triage → assign → start → comment → resolve → reopen → resolve → close, each by the right person; SLA queues for support only |
| `organisation-and-users` | A sub-department, a position, an assignment; a deactivated account is locked out and comes back |
| `approval-flows` | A two-step flow and a rule; a matching purchase needs the manager and then the Head of Finance |
| `api-clients` | Register, scope, a key shown once, the key on the external API, usage, revoke → 401, audit |
| `accessibility` | axe (WCAG 2.x A/AA, colour contrast included) on the main pages, signed in, in both the light and the dark scheme (18 tests) |

## Writing tests here

- Find things the way people do: `getByRole`, `getByLabel`, visible text. If something can't be found that way, that's usually an accessibility bug in the app.
- `as('alice')` (support/fixtures.ts) gives a page signed in as a demo person, in a browser context of its own, so several people can act in one test.
- Names carry this run's id (`unique()`, `runId`), so the suite can run again on the same stack.
- Wait for **this** action's outcome (its message, a closed dialog, a changed status), not for "any alert": an older one may still be on screen.
