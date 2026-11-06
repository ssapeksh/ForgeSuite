# ADR-006: API key format, storage and lifecycle

- **Status:** Accepted
- **Date:** 2026-11-06
- **Context slice:** Phase 4 · P4-1 (`feature/devgate-clients-keys`); P4-2 (authentication, scopes, rate limits: [ADR-018](ADR-018-external-api-authentication-and-rate-limits.md)) and P4-3 (usage) build on it
- **Relates to:** [ADR-001](ADR-001-identity-and-roles.md) (people sign in with Keycloak; keys are for applications), [ADR-004](ADR-004-optimistic-concurrency.md) (If-Match on client edits)

## Context

External applications (a partner shop, a reporting tool) will call a small ForgeSuite API without a person signing in. They need credentials that can be issued, limited to what they may do, revoked at once and replaced without an outage, and that are useless to anyone who steals the database.

## Decision

### Format

`fsk_{keyId}_{secret}`, for example `fsk_7GqK2mXv9TbA_X3c…` (60 characters):
- `fsk_`: a recognisable prefix, so secret scanners and people can tell what leaked.
- `keyId`: 12 random base62 characters. **Public**: shown in lists and logs, the indexed lookup when a key is used.
- `secret`: 32 bytes (256 bits) from `RandomNumberGenerator`, base64url (43 characters).

### Storage

Only `HMAC-SHA256(secret)` keyed with a server-side **pepper**, plus a 4-character hint (the secret's last four characters) for display. Verification recomputes the HMAC and compares with `CryptographicOperations.FixedTimeEquals`.
- The pepper comes from configuration, `DevGate:KeyPepper` (≥ 32 characters): User Secrets in Development, an environment variable or secret store elsewhere. **Outside Development the API refuses to start without it** (`ValidateOnStart`). In Development a clearly labelled development-only pepper is used if none is set, and the API logs a warning at startup.
- Changing the pepper invalidates every key. A pepper rotation would need a second, versioned pepper (future work).

### Lifecycle

- **Issue:** the plaintext is in exactly one response (`201`, `Cache-Control: no-store`), never stored, never logged, never shown again. Default lifetime 365 days, at most 730.
- **Revoke:** stops the key at once; recorded with who and why. Revoking twice: `409 key.already_revoked`. A row version makes two simultaneous revokes produce one 200 and one 409.
- **Rotate:** issues a replacement; the old key keeps working for a grace period (default 24 h, at most 168 h, never beyond its own expiry) and links to its replacement. Only a usable, not yet rotated key can be rotated.
- **Status** (derived, not stored): Active, Retiring (rotated, within grace), Expired, Revoked.
- Keys belong to an **API client** (admins only manage clients: register, edit with If-Match, deactivate, scopes, one active plan at a time). A deactivated client gets no new keys, and its keys stop working (enforced since P4-2, ADR-018).
- **Audit:** every administrative action writes an `AdminAuditRecord` in the same transaction: action, entity, actor, correlation id, and JSON details that identify keys by id and hint only.

### Transport (enforced since P4-2, ADR-018)

The `X-Api-Key` header only. Keys in query strings are refused (`400 api_key.in_query`): URLs end up in logs, browser history and proxies.

## Consequences

- A database dump doesn't reveal keys, and can't be used to test guesses without the pepper.
- Verification is one HMAC (microseconds), so it can run on every request; there's no slow password hash to tune.
- Lost keys can't be recovered, only rotated or replaced: that is the point.
- The pepper is now a deployment secret like the database password; losing it means re-issuing every key.

## Alternatives considered

- **bcrypt / Argon2 / PBKDF2:** designed for low-entropy passwords. A 256-bit random secret can't be brute-forced, so a slow hash only adds latency to every request.
- **Plain SHA-256 without a pepper:** fine against guessing, but a leaked table plus a leaked key list could be matched; the pepper adds a second, separately stored secret.
- **Encrypted (recoverable) keys:** makes the server able to show keys again, which also makes it able to leak them.
- **JWTs for clients (OAuth client credentials via Keycloak):** the industry standard for service-to-service, and the right choice for a larger system; ForgeSuite's scope asks for its own key management, rate limits and usage per client (DevGate), so keys it can revoke instantly fit better here.
