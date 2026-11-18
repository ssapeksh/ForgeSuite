# ADR-014: Web app sign-in and token handling (public PKCE client in the browser)

- **Status:** Accepted
- **Date:** 2026-10-31
- **Builds on:** [ADR-001](ADR-001-identity-and-roles.md) (tokens come from an OIDC provider), [ADR-011](ADR-011-keycloak-for-development.md) (Keycloak, client `forgesuite-web`), [ADR-012](ADR-012-user-account-lifecycle.md) (account status gate)

## Context

Slice U4 adds the first web client (`frontend/`, Vite + React + TypeScript). It has to sign people in with Keycloak, call the API with an access token, and keep working when the 5-minute access token expires.

A single-page app runs entirely in the browser: anything it holds, including tokens, is reachable by any script running on the page. There are two mainstream designs:

1. **Public client in the browser:** the SPA runs Authorization Code + PKCE itself, holds the tokens, and sends `Authorization: Bearer …` to the API.
2. **Backend-for-frontend (BFF):** a server-side component does the OIDC flow as a confidential client and keeps the tokens; the browser only gets an `HttpOnly` session cookie and calls the API through the BFF.

The IETF's *OAuth 2.0 for Browser-Based Applications* (draft BCP) ranks the BFF as the most secure option and the public PKCE client as acceptable for applications whose risk allows it.

## Decision

**The SPA is a public OIDC client using Authorization Code + PKCE (S256)**, with `oidc-client-ts` and `react-oidc-context`:

| Concern | Decision |
|---|---|
| Flow | Authorization Code + PKCE S256 (never the implicit flow). Keycloak client `forgesuite-web`: public, standard flow only, redirect and post-logout URIs `http://localhost:5173/*` |
| Token storage | **`sessionStorage`** (decision 2a, 2026-10-31): survives a reload, cleared when the tab closes, not shared between tabs. Never `localStorage` |
| Renewal | `automaticSilentRenew` with the **refresh token** before the access token expires; no hidden iframe |
| API calls | `Authorization: Bearer <access token>`, read on every request (`createApiClient`), so a renewed token is used straight away. No cookies, so no CSRF surface |
| Register | `signinRedirect({ prompt: 'create' })` opens Keycloak's registration page; email verification and approval follow ADR-011/012 |
| Sign out | Clear the TanStack Query cache, then `signoutRedirect()`: Keycloak's end-session endpoint with `id_token_hint`, back to Home |
| Account status | After sign-in the app reads `GET /api/users/me` and routes Active → Dashboard, Pending → "awaiting approval", anything else → "account closed" (fails closed, like the API gate). A `403 user.not_active` from any call reloads `me` |
| API address | `https://localhost:7181` in development. The HTTP port redirects, and browsers refuse redirected CORS preflights (ISSUE-031) |
| Configuration | `VITE_API_BASE_URL`, `VITE_OIDC_AUTHORITY`, `VITE_OIDC_CLIENT_ID` in `frontend/.env.development` (public values only; committed) |

## Consequences

- **XSS is the main threat.** A script injected into the page could read the tokens from `sessionStorage` (or, with in-memory storage, call the API as the user anyway). Mitigations: React escapes output by default, no `dangerouslySetInnerHTML`, pinned dependencies with `npm audit` on runtime packages in CI, short-lived access tokens (5 minutes). A Content-Security-Policy is added when the app is hosted (Phase 7).
- **No CSRF:** the API authenticates only by the `Authorization` header, which browsers never attach automatically.
- **Refresh tokens live in the browser.** Keycloak's SSO idle timeout (30 minutes) bounds them. Refresh-token rotation can be switched on in the realm later without code changes.
- **Keycloak must allow the SPA's origin** (`webOrigins`) for the token endpoint, and the API must allow it in CORS (with `ETag` exposed, ADR-004). Both are already configured.
- The design stays provider-neutral: `oidc-client-ts` speaks plain OIDC, so Entra ID or Auth0 means new settings, not new code (ADR-001).

### Amendment 1 (2026-11-18, P7-2, Phase 7 decision 9a): CSP at the gateway; the BFF stays a pre-production requirement
- The Demo stack's gateway ([ADR-020](ADR-020-gateway-one-origin-security-headers.md)) serves the app, the API and Keycloak on **one HTTPS origin** and sends a strict **Content-Security-Policy** with every page: `script-src 'self'` (no inline or third-party script can run), `connect-src 'self'` (an injected script can't send tokens to another host), `frame-ancestors 'none'`, `object-src 'none'`, `base-uri 'self'`. `style-src` allows `'unsafe-inline'` because MUI/emotion injects `<style>` tags. That's a weaker spot for CSS injection, but not script execution.
- That's the mitigation this ADR promised "when the app is hosted". On one origin, CORS isn't needed in the stack at all.
- **Revisited and kept:** the public PKCE client with `sessionStorage`. A BFF (cookie session, tokens server-side, CSRF protection, Data Protection keys shared and persisted, ADR-019) is **still required before real data or an internet-facing deployment**. For the local demo, CSP plus 5-minute tokens is the accepted risk.

## Alternatives considered

| Option | Why not (now) |
|---|---|
| **BFF** (e.g. a YARP-based host with cookie sessions) | Strongest option: tokens never reach the browser. It needs a new server component, session storage and CSRF protection, which is a Phase 7 concern (the gateway). **Revisit** before real data or an internet-facing deployment |
| Tokens in memory only (decision 2b) | Slightly harder to steal, but every reload does a full redirect round-trip; XSS can still use the session while the page is open |
| Tokens in `localStorage` | Shared by every tab and kept indefinitely; the widest exposure for no benefit |
| Implicit flow | Deprecated by OAuth 2.1: tokens in the URL, no refresh tokens, no PKCE |
| Keycloak's own JS adapter (`keycloak-js`) | Ties the client code to Keycloak; `oidc-client-ts` works with any certified provider |
| Silent renew through a hidden iframe | Breaks when browsers block third-party cookies on a different site; refresh tokens don't depend on cookies |
