# ADR-011: Keycloak for development now; self-registration with approval; account emails; no SMS

- **Status:** Accepted
- **Date:** 2026-10-20
- **Amends:** [ADR-001](ADR-001-identity-and-roles.md) (timeline: the external provider arrives before Phase 7)

## Context

Phase 1 (FlowForge) is complete, and the next step is the user interface (Home, login, logout, registering users, forgot password, email, SMS). That moves Phase 6 forward (scope and order change, ISSUE-025).

ADR-001 already decided that **the API never issues tokens or stores passwords**. Humans sign in with an external OpenID Connect provider, and switching to it needs configuration only. In development, tokens came from `dotnet user-jwts`, which has no login page, no registration and no email. A real UI therefore needs the real provider now.

The user's decisions (2026-10-20):
- **Keycloak** now.
- **Self-registration with admin approval.**
- **Account emails only** (verify email, set or reset password); app notifications later.
- **No SMS** for now.
- Every tool must be **industry standard and free to use**.

## Decision

### Keycloak runs locally in Docker
- `deploy/docker/compose.dev.yml` starts **Keycloak 26.7.5** (Apache 2.0) in `start-dev` mode and **Mailpit v1.31.4** (MIT), a local SMTP server with a web inbox. Both are bound to `127.0.0.1` only. SQL Server stays on the developer's own instance.
- The **realm is code**: `deploy/keycloak/forgesuite-realm.json` is imported on first start (`--import-realm`) and is the source of truth.
  - It contains no secrets, apart from **demo users' passwords**, which are for local demos only.
  - Keycloak's own admin credentials come from a git-ignored `.env` (`.env.example` is committed).
- Versions are pinned, because realm-export details change between Keycloak versions.

### The realm `forgesuite`
| Area | Setting | Why |
|---|---|---|
| Registration | **On** | Self-sign-up (user decision) |
| Email | **Verify email before first login**; **forgot password** on; SMTP → `mailpit:1025` in development | Proves the address belongs to the person; resets go to that address |
| Passwords | `length(12) and notUsername and notEmail` | NIST SP 800-63B: length matters more than composition rules; no periodic expiry |
| Brute force | Temporary lockout after 5 failures, growing to 15 minutes; **never permanent** | Slows guessing without letting an attacker lock real users out for good |
| Second factor | **TOTP** (authenticator app, RFC 6238) available in the account page | Phishing-resistant enough for v1; free; no carrier |
| SMS | **Not offered** | NIST 800-63B lists SMS one-time passwords as a *restricted* authenticator (SIM swap, number porting, interception). It also needs a paid provider, and in India sender/template registration (TRAI DLT) before any message is delivered |
| Tokens | Access token 5 minutes; SSO idle 30 minutes | Short-lived bearer tokens; the web app renews them |
| Roles | Realm roles `Requester` (**default for every new account**), `Approver`, `InventoryOperator`, `SupportAgent`, `Admin` | Same names as ADR-001. Admins grant extra roles in the Keycloak console |
| Token shape | Audience mapper → `aud` includes `forgesuite-api`; realm roles copied into a flat **`role`** claim | The API validates the audience and reads roles from `role` (`ClaimNames.Role`). Keycloak's internal roles (`offline_access`, …) also appear and are ignored |

### Clients
- **`forgesuite-web`:** the React app (Slice U4). A **public** client (a browser can't keep a secret), **Authorization Code with PKCE (S256) required**, redirects limited to `http://localhost:5173/*`. No implicit flow and no password grant.
- **`forgesuite-dev-cli`:** **development only**. It uses the password grant so the `.http` file, smoke scripts and humans at a terminal can get a token. OAuth 2.1 removes this grant; it never appears in a production realm.

### The API
- Development config: `Authority = http://localhost:8080/realms/forgesuite`, `RequireHttpsMetadata = false` (dev only), `ValidAudiences = ["forgesuite-api"]`.
- The API downloads the discovery document and signing keys (JWKS), so there is **no shared secret**, and key rotation is automatic.
- `dotnet user-jwts` tokens are no longer accepted in Development. **Integration tests are unchanged**: they sign their own tokens with a test key (ADR-001).
- No code changes beyond configuration, as ADR-001 promised.

### Demo users and existing data
- The realm imports demo users alice…frank (`Requester`) and `admin` (`Admin`) with **fixed user ids**. Keycloak's user id is the token's `sub`, which `AppUser.ExternalSubjectId` stores.
- `DemoOrganizationSeeder` links each demo name to that id. A row created earlier under a `dotnet user-jwts` subject (`"alice"`) is **re-linked** (`AppUser.RelinkTo`), so the person keeps their internal id, positions, requests and history. That is the remapping ADR-001 anticipated when the provider changes.

### Self-registration with approval
A newly registered account can sign in once its email is verified, but **ForgeSuite** decides whether it may do anything (`AppUser.Status`, Slice U2). Roles stay in the token (ADR-001); approval is ForgeSuite's own state. ForgeSuite does not call the Keycloak admin API (YAGNI).

### Amendment 1 (2026-11-18, P7-1): the issuer when the API runs in a container ([ADR-019](ADR-019-containers-migrations-demo-environment.md) §5)
In the Docker stack the browser reaches Keycloak at `http://localhost:8180`, but the API container can't: its `localhost` is itself, and it reaches Keycloak as `http://keycloak:8080`. Keycloak names its issuer after the URL a request used, so a browser token (`iss = localhost:8180`) would fail the API's issuer check against metadata fetched from `keycloak:8080`.
- **Keycloak:** `KC_HOSTNAME=http://localhost:8180`, so every token carries one public issuer, plus `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` so callers on the container network get endpoint URLs they can reach.
- **API:** `MetadataAddress=http://keycloak:8080/realms/forgesuite/.well-known/openid-configuration` and `RequireHttpsMetadata=false` (inside the network only). Issuer and keys still come from that document, and its `issuer` is the public URL.
- Configuration only, in `deploy/docker/compose.yml`; Development (API on the host, Keycloak on `localhost:8080`) is unchanged. Verified by the P7-1 smoke run: a token from `localhost:8180` is accepted by the API in the container.
- The stack's Keycloak still runs `start-dev` with the demo realm (Phase 7 decision 8a). Production-mode Keycloak (its own database, TLS, no dev client) remains pre-production work.

### Amendment 2 (2026-11-18, P7-2): Keycloak behind the gateway at `/auth` ([ADR-020](ADR-020-gateway-one-origin-security-headers.md))
- In the stack, Keycloak is served on the app's own origin: `KC_HTTP_RELATIVE_PATH=/auth` and `KC_HOSTNAME=https://localhost:8443/auth`. The issuer becomes `https://localhost:8443/auth/realms/forgesuite`, and the API's `MetadataAddress` becomes `http://keycloak:8080/auth/realms/forgesuite/.well-known/openid-configuration`.
- `KC_PROXY_HEADERS=xforwarded`: the gateway tells Keycloak the browser used HTTPS, so its session cookies are `Secure`.
- `forgesuite-web` also allows `https://localhost:8443/*` (redirect and post-logout) and that web origin. Development's `http://localhost:5173` entries are unchanged. An existing development Keycloak volume keeps its imported realm and isn't affected.
- Keycloak keeps its own CSP and framing headers; the gateway doesn't override them for `/auth`.

## Consequences

- Developers run `docker compose … up -d` before starting the API in Development (one command, documented in `backend/README.md`).
- Sign-in, registration, verification, reset and TOTP all come for free, maintained by the Keycloak project. ForgeSuite holds no password code.
- **Production** later needs a real Keycloak deployment (a database, TLS, its own hostname), a production realm without the dev client and demo users, and a real SMTP provider. That remains Phase 7 work, and switching is configuration only.
- Keycloak's login pages look like Keycloak until a ForgeSuite theme is added (optional, later).
- Docker Desktop is free for personal use, education and companies under 250 employees and under $10M revenue. Podman (Apache 2.0) is the drop-in alternative if that ever applies.
- App notification emails ("a request is waiting for you") are **not** covered. They need an outbox in ForgeSuite: a later slice.

## Alternatives considered

- **ASP.NET Core Identity (own passwords):** rejected in ADR-001, and again here. It means owning hashing, lockout, reset tokens and rate limits ourselves, plus a migration later.
- **Hosted providers (Auth0, Okta, Entra External ID):** excellent, but paid beyond free tiers and need internet access. Keycloak keeps everything local and free, and is still swappable by configuration.
- **Keep `dotnet user-jwts` and fake a login in the UI:** fastest, but there'd be no real registration, email or reset, and the UI's auth code would be thrown away later.
- **MailHog instead of Mailpit:** unmaintained since 2020; Mailpit is its maintained successor.
- **SMS one-time passwords:** see the table. They may return for notifications through an outbox and a provider, not for sign-in.
