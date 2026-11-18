# ADR-020: The gateway: one HTTPS origin, security headers, per-IP limits

- **Status:** Accepted
- **Date:** 2026-11-18
- **Context slice:** Phase 7 · P7-2 (`feature/gateway`); builds on [ADR-019](ADR-019-containers-migrations-demo-environment.md)
- **Relates to:** [ADR-011](ADR-011-keycloak-for-development.md) (Keycloak; amendment 2), [ADR-014](ADR-014-spa-authentication-and-tokens.md) (CSP; BFF still pending), [ADR-018](ADR-018-external-api-authentication-and-rate-limits.md) (per-IP limits), Gate 3 (no HSTS)

## Context

After P7-1 the stack had three public addresses: the API (:5280), Keycloak (:8180) and, not yet containerised, the web app. Earlier ADRs left four things to "the gateway, Phase 7":
- a Content-Security-Policy (ADR-014);
- HSTS (Gate 3);
- per-IP rate limits (ADR-018);
- forwarded headers.

The scope asks for a gateway/reverse proxy "such as YARP" and for the web app in a container.

## Decision

### 1. One origin
A new **`ForgeSuite.Gateway`** (ASP.NET Core + YARP 2.3.0, MIT) is the stack's only public entry point:

| Path | Goes to |
|---|---|
| `/api/*`, `/external/*`, `/health/*` | the API |
| `/auth/*` | Keycloak (`KC_HTTP_RELATIVE_PATH=/auth`, `KC_HOSTNAME=https://localhost:8443/auth`, `KC_PROXY_HEADERS=xforwarded`) |
| everything else | the web app (nginx; client-side routes get `index.html`) |
| `/gateway/health` | the gateway itself |

- `https://localhost:8443` (the developer's trusted ASP.NET dev certificate, exported to a git-ignored PFX); `http://localhost:8000` only redirects there. The API and Keycloak no longer publish ports.
- Routes and destinations are configuration (`ReverseProxy` in the gateway's `appsettings.json`). The gateway references no ForgeSuite project: it knows paths, not modules. Splitting a module into its own service later means a new cluster, not new code.
- YARP **actively probes** the API's `/health/ready` every 10 s.
- One origin means **no CORS** in the stack, and Keycloak's cookies stay first-party.

### 2. Security headers (gateway, every response)
- `Content-Security-Policy`: `default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self'; frame-src 'none'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'`. Styles need `'unsafe-inline'` (MUI/emotion).
- `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy: strict-origin-when-cross-origin`, `Cross-Origin-Opener-Policy: same-origin`, `Permissions-Policy` (camera, microphone, geolocation, payment off). The `Server` header is removed.
- They're set when the response starts, so they win over a destination's.
- **`/auth` keeps Keycloak's own CSP and framing rules** (`SecurityHeaders:OwnPolicyPrefixes`); its login and admin pages would break under the app's policy. It still gets `nosniff` and the referrer policy.

### 3. HTTPS and HSTS
- All plain-HTTP requests get a 307 to HTTPS.
- HSTS for one year, **but not for `localhost`** (ASP.NET Core's default exclusions). Browsers apply HSTS per host, not per port, so a `localhost` HSTS header would force HTTPS on every local server: Vite (:5173), the dev Keycloak (:8080). On a real host name the header is sent; the tests show both cases.

### 4. Per-IP limits (amends ADR-018)
`/external/*`: a fixed window per client IP address, 120 a minute (`RateLimits:ExternalPerIp`), 429 with `Retry-After`. It counts calls with bad or missing keys too.

### 5. Forwarded headers
- YARP **sets** `X-Forwarded-For/Proto/Host/Prefix` and replaces what the client sent.
- The API believes them only from `ForwardedHeaders:KnownNetworks`: the stack's fixed subnet `172.31.250.0/24`, and only the host `localhost`. Its `Location` headers then name `https://localhost:8443/…`, not `http://api:8080/…`.
- With nothing configured (Development, tests) the API ignores the headers. Without that guard, ASP.NET Core's middleware with an empty list would trust everyone.

### 6. The web app image
- `frontend/Dockerfile`: node 24.22.1 builds it, `nginx-unprivileged:1.31.7` (non-root, :8080) serves it.
- Hashed `/assets/*` are cached for a year (`immutable`); `index.html` is `no-cache`, so a release shows on the next visit.
- **Configuration is fixed at build time**: `VITE_API_BASE_URL=/` (same origin; openapi-fetch turns `/` into relative URLs) and the authority `https://localhost:8443/auth/realms/forgesuite`. One image per environment. Runtime configuration (a `config.json` served by nginx) is the change if images must move between environments unchanged.

## Consequences

- `GatewayTests` (15, red-proved by 6 planted bugs):
  - each path reaches its destination unchanged;
  - forged `X-Forwarded-*` are replaced;
  - the headers are on web and API responses, and Keycloak keeps its own;
  - HSTS goes to a real host name and not to localhost;
  - HTTP redirects;
  - `/external` gets 429 per IP while `/api` doesn't;
  - the gateway's health doesn't depend on destinations.
- `ForwardedHeadersTests` (3, red-proved ×2): the public `Location` comes only from the trusted network.
- The stack smoke run covers what unit tests can't: the real certificate, nginx caching, deep links, Keycloak's issuer under `/auth`, a token from `/auth` accepted by the API, the per-IP 429, and **headless Edge rendering the app under the CSP**.
- **One more file to set up:** the exported certificate and its password (`.env.example`).
- **Not production:** the certificate is a development one, Keycloak still runs `start-dev`, there's one gateway instance, and limits live in memory per instance. The `'unsafe-inline'` styles are a documented CSP weakness.

## Alternatives considered

| Option | Why not |
|---|---|
| nginx as the reverse proxy too | Fine technically; the scope names YARP, and a .NET gateway is tested like the API (WebApplicationFactory) and can grow into the BFF (ADR-014) |
| Keycloak on its own origin (:8180) | Two origins, so CSP `connect-src` must list it, plus CORS and a second certificate. One origin is simpler and keeps cookies first-party |
| HSTS on localhost too | Breaks every other local HTTP server in that browser until the max-age expires |
| Security headers in nginx | Would only cover the web app; the gateway covers API and errors too, in one place |
| Trust forwarded headers from anywhere (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`) | Anyone who reaches the API could forge them; a known network is explicit |
| Runtime configuration for the web image now | One environment exists; build-time values are simpler, and the change is noted |
| CSP nonces for styles | Needs per-response nonce plumbing through emotion and nginx; `'unsafe-inline'` for styles only is the common trade-off |
