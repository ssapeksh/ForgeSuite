# ForgeSuite — Web app (`forgesuite-web`)

The React + TypeScript client for the ForgeSuite API. Slice U4 delivered the shell: public Home, sign-in / register / sign-out through Keycloak, the account-status pages and the Dashboard. Slice U5 added **Admin › Registrations** (`/admin/registrations`): approve a new account with an optional position, or reject it with a reason. Design decisions: [ADR-014](../docs/adr/ADR-014-spa-authentication-and-tokens.md).

## Stack

All MIT or Apache-2.0, versions pinned exactly in `package.json` (`.npmrc`: `save-exact`, `engine-strict`).

| Need                 | Choice                                                                                   |
| -------------------- | ---------------------------------------------------------------------------------------- |
| Build and dev server | Vite                                                                                     |
| UI                   | React 19, TypeScript (strict), MUI (Material UI core)                                    |
| Routing              | React Router                                                                             |
| Server state         | TanStack Query                                                                           |
| Sign-in              | `oidc-client-ts` + `react-oidc-context` (Authorization Code + PKCE)                      |
| API client           | `openapi-fetch`, types generated from the API's OpenAPI document by `openapi-typescript` |
| Forms                | React Hook Form + Zod (schemas mirror the API's limits)                                  |
| Tables               | MUI X Data Grid (community, MIT), loaded only on the admin page                          |
| Tests                | Vitest, Testing Library, MSW (mock API)                                                  |
| Quality              | ESLint (`typescript-eslint` strict, React Hooks), Prettier                               |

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

## Scripts

Run from `S:\Project\ForgeSuite\frontend`:

| Command                                                       | What it does                                                               |
| ------------------------------------------------------------- | -------------------------------------------------------------------------- |
| `npm run dev`                                                 | Dev server with hot reload                                                 |
| `npm test`                                                    | Unit and component tests once (`npm run test:watch` to keep watching)      |
| `npm run lint` · `npm run typecheck` · `npm run format:check` | What CI checks                                                             |
| `npm run build`                                               | Type-check and production build into `dist/`                               |
| `npm run gen:api`                                             | Regenerate `src/api/schema.d.ts` from the running API's `/openapi/v1.json` |

**After changing an API contract** (a DTO, a route, an enum): run the API, then `npm run gen:api`, and commit the regenerated `schema.d.ts` together with the backend change. The compiler then shows every place the web app has to follow.

## Layout

```
src/
  app/        App (providers), routes, theme, TanStack Query client
  auth/       OIDC settings, useMe (GET /api/users/me), AccountGate, AccountStatusRoute, RequireRole, sign-out
  api/        schema.d.ts (generated), typed client (bearer token, ETag / If-Match), ProblemDetails → messages
  layout/     AppShell (top bar, user menu, skip link), loading and error panels
  features/   home/, dashboard/, account/ (awaiting approval, account closed), admin/registrations/, Forbidden and NotFound pages
  test/       MSW server and fixtures, renderApp (real routes with a fake sign-in); setup fails a test on an
              unmocked request or any console.error / console.warn (ISSUE-037)
```
