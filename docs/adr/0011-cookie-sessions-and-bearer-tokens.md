# ADR 0011: Cookie sessions for browsers, bearer tokens for machines

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §4, §15

## Context

People use a browser console and machines send transfers. The system stores no passwords and works with any OIDC issuer.

## Decision

Browsers sign in with the OIDC code flow and PKCE, then hold a `__Host-` cookie (Secure, HttpOnly) for a server-side session with idle and absolute timeouts, revoked on role change. Unsafe cookie requests need an antiforgery header, SameSite and an Origin check. Machine clients use client-credentials bearer tokens. Data Protection keys are kept in PostgreSQL, encrypted with a certificate.

## Alternatives

| Alternative | Why not |
|---|---|
| Tokens held by the single-page app | Any script running in the page could read them |

## Consequences

- No tokens in the browser.
- CSRF defences are required, and there is a session store to run.

## Reverse this if

The console has to call the API from a different site, where cookie and CSRF protections no longer fit.
