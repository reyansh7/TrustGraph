# ADR 0035: Phase 1 changes to the baseline

- **Status:** Accepted 2026-12-22 by one developer; decisions 4 and 5 answer that developer's requirements and await review; decisions 6 and 7 were added on 2026-12-23 while building M7 and await review; decision 8 was added the same day, to remove the findings in the proxy image, and awaits review; the second developer's approval is pending
- **Evidence:** Judgement. Decision 5 is tested from Phase 1 M1, the others from the milestone that builds them
- **Source:** [Phase 1 plan](../phases/phase-1-plan.md), deviations F1, F3 and F5, and the approval of that plan

## Context

Building the walking skeleton needs a few things the frozen baseline did not cover, or covered differently.

## Decision

1. **Sign-in and health endpoints.** Add `GET /auth/login`, the OIDC callback `/signin-oidc`, `POST /auth/logout`, `GET /api/v1/session`, `GET /health/live` and `GET /health/ready`.
2. **EF Core migrations start in Phase 1**, not Phase 2 as in [ADR 0026](0026-reference-ddl-with-invariant-tests.md). The first migration runs the reference SQL unchanged.
3. **Idempotency keys are scoped to the authenticated principal:** how it authenticated (browser session or bearer token), the token issuer and the subject. A browser user and a machine client can never share a key, and neither can two issuers.
4. **Sign-in endpoints take no `Idempotency-Key`**, narrowing [ADR 0031](0031-strict-wire-formats.md). They create no record. Signing out twice has the same effect as once and is protected by the antiforgery token; the callback is protected by the OIDC state and nonce. Every `POST` under `/api/v1` still requires a key.
5. **A partial engine library reports major version 0.** While any function declared in `tg.h` is missing, the library reports 0.1, so a caller built for ABI 1.0 refuses it. A caller of a partial library requires that exact version. It reports 1.0 only when every declared function is exported, and a test compares the two.
6. **The API looks up the graph address again every 10 seconds** (narrowing [ADR 0010](0010-grpc-with-service-token.md)). Otherwise it looks only when a connection breaks, so a worker added beside healthy or merely failing ones is never used.
7. **The API reads a caller's address from `X-Forwarded-For` only when the request comes from `TG_TRUSTED_PROXY_NETWORK`**, a CIDR range. It is used to limit requests from callers without a token. Unset means the header is ignored.
8. **The proxy is built from source**, not taken from the official Caddy image: Caddy v2.11.9 with a patched Go and patched libraries, on an empty base image ([the findings](../threat-model/caddy-vulnerabilities.md)). Patching it is now our job. Go back to the official image once a Caddy release passes the same scan.

## Alternatives

| Alternative | Why not |
|---|---|
| A hand-written SQL migration runner | A second migration tool beside the one ADR 0026 chose |
| Scope keys by OIDC client ID | All browser users share one client, so their keys would collide |
| Require a key on sign-out | A browser form cannot send the header, and there is nothing to deduplicate |
| Report ABI 1.0 and document the missing functions | A caller would pass the version check and then fail on a missing symbol |
| Export the missing functions and return an error | Stubs that look like a complete library |
| Wait for a Caddy release with the fixes | No date, and the scan job fails until then |
| Accept the findings in writing | They could be fixed |
| Copy the built binary over the one in the official image | The vulnerable one stays in a layer, and its Alpine packages still need unpinned upgrades |

## Consequences

- The public contract gains endpoints; the OpenAPI file and its checks change with them.
- Phase 2 must raise the version to 1.0 in the same change that exports the last function.

## Reverse this if

A client needs sign-in without a browser, or a partial library must be shipped to a caller built for ABI 1.0.
