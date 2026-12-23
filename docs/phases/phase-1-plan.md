# Phase 1 plan: walking skeleton and security baseline

Status: **approved** by one developer, 22 December 2026, with D1, D2, F1 to F8 and the requirements in section 9. F9 was added with the licence change and awaits approval. Later the same day the developer asked for all of Phase 1 to be completed, so the review stops between milestones are waived; each milestone still gets its note, and the second developer's review is still owed. Branch: `reyansh/phase1-walking-skeleton`.

Baseline: [architecture §15, §16, §21](../architecture/trust-graph-v1.2.md). Phase 0 items still open are tracked separately in [phase-0-outstanding.md](phase-0-outstanding.md).

## 1. Goal

One authenticated request goes through every layer, and a clean `docker compose up` works on amd64 and arm64.

It matters because the joints between components (authentication, database roles, gRPC, native interop, containers) are where late surprises come from. Phase 1 proves them while the code is still small.

```
browser or machine client
   | HTTPS
 caddy ----------------> keycloak (sign-in)
   |
  api ---- write ------> PostgreSQL <---- reads stream heads ---- graph
   |                                                                |
   +------------------- gRPC + service token -------------------> graph
                                                                    | P/Invoke
                                                            C++ engine library
```

## 2. What the slice does

| Request | Path | Proves |
|---|---|---|
| `POST /api/v1/entities` | client, api, PostgreSQL | sign-in, roles, CSRF, idempotent write |
| `GET /api/v1/graph/status` | client, api, gRPC, graph worker, PostgreSQL and C++ engine, and back | every layer |

**No financial data reaches the C++ graph in this phase.** Entities change no graph, and the only thing the engine contributes to the reply is that it is loaded, matches the .NET struct layout and is healthy. Transfers, queries and the applier arrive in Phases 2 and 3.

Not in Phase 1: transfers, accounts, imports, graph queries, leases, scheduling, risk rules, `integrity`, the console.

## 3. Decisions (both approved as recommended)

| # | Question | Recommendation | Alternative and its cost |
|---|---|---|---|
| D1 | What flows end to end? | Entity write and graph status, as in section 2 | A transfer through to a neighbourhood query: far more convincing to watch, but it pulls the neighbourhood query from Phase 2 and the applier from Phase 3 into this phase |
| D2 | Where do browser sessions live? | Server-side in PostgreSQL now, with idle and absolute timeouts, as [ADR 0011](../adr/0011-cookie-sessions-and-bearer-tokens.md) says. Revocation on role change stays in Phase 5 | A self-contained cookie until Phase 5: less code, but contradicts ADR 0011 for four phases |

## 4. Deviations and additions, flagged before implementing

| # | What | Why |
|---|---|---|
| F1 | New endpoints: `/auth/login`, `/signin-oidc`, `/auth/logout`, `GET /api/v1/session` (who am I, and the antiforgery token), `/health/live`, `/health/ready` | A browser cannot sign in or send a safe POST without them. Health is in architecture §13 but not in the OpenAPI file. An additive contract change |
| F2 | The engine exports only five functions of `tg.h`, so the library is not a complete ABI 1.0 until Phase 2 | No stubs that pretend to work |
| F3 | EF Core migrations start now, not in Phase 2. The first one runs the reference SQL unchanged, and its invariant tests run against the result | The `migrate` container needs a migration tool, and [ADR 0026](../adr/0026-reference-ddl-with-invariant-tests.md) already chose EF Core. One schema definition, not two |
| F4 | Idempotency keys are built now for entities, ahead of Phase 2 | [ADR 0031](../adr/0031-strict-wire-formats.md) requires a key on every `POST` |
| F5 | The "client" that scopes a key is the signed-in subject (`sub`) | All browser users share one OIDC client, so scoping by client would let them collide |
| F6 | `integrity` is left out of Compose | It has nothing to do until Phase 5 |
| F7 | "Clean `docker compose up`" is preceded by one command that generates secrets | No secret is committed to a public repository |
| F8 | Phase 1 starts before Phase 0 is accepted | Your instruction. The open items are tracked |
| F9 | CodeQL is dropped from CI | The proprietary licence ([ADR 0036](../adr/0036-proprietary-licence.md)) means its terms no longer allow it. Compiler and .NET SDK analyzers instead; a replacement scanner would need your approval |

F1, F3 and F5 change the frozen baseline and are recorded in [ADR 0035](../adr/0035-phase-1-baseline-changes.md). Like any change it needs both developers' approval; the second one is tracked with the Phase 0 items. D2 needs no record, and F2 and F4 end in Phase 2.

Anything further that changes the architecture stops the work until you decide.

## 5. Rules for every milestone

- Test first, watched failing, then the code.
- Database and native tests **fail** when PostgreSQL or the library is missing. They never skip.
- Deny by default from the first API code: a test lists every endpoint and requires each to be one of three kinds: needs a role, needs any signed-in user (`/api/v1/session`, `/auth/logout`), or is named as anonymous.
- Each milestone adds the CI job for what it creates, so evidence does not pile up at the end.
- No secrets in Git, logs or images. Every image is pinned by digest and runs as non-root.
- Work ends with a short note in `docs/phases/milestones/` (what, why, concepts, how to test and debug, limits), then **stops for your review**. You commit.

## 6. Milestones

Commands run inside the `trustgraph-dev` container unless stated.

### M1: Engine library

- **Build:** `engine/CMakeLists.txt`, `CMakePresets.json` (`gcc`, `clang`, `asan`), `engine/src/`, `engine/tests/`, the CI job `engine` for both architectures. Functions: `tg_abi_version`, `tg_layout_info`, `tg_graph_create`, `tg_graph_destroy`, `tg_graph_stats`.
- **Tests first:** the 125 layout values; a short buffer; null and wrong-version arguments; empty-graph statistics; an allocation failure returns a status and never an exception; exactly five symbols exported.
- **Done when:** `cmake --preset P && cmake --build --preset P && ctest --preset P` passes for all three presets.
- **Concepts:** linking and symbol visibility, ABI stability, why no exception may cross a C boundary, sanitizers.

### M2: .NET solution and native interop

- **Build:** `backend/` solution, central package versions, lock files; `TrustGraph.Native` with `LibraryImport`, a `SafeHandle` for the graph, and a startup check of version and layout. The layout report is positional, so .NET mirrors all 18 structs, not only those used now. CI job for .NET on both architectures. Projects declare the proprietary licence and are not packable.
- **Tests first:** the real library passes the check; a deliberately mismatched struct stops startup and names the struct and field; a disposed handle cannot be used.
- **Done when:** `dotnet test backend` passes against the library built in M1.
- **Concepts:** P/Invoke, marshalling, blittable types, handle lifetime.
- **Debug exercise:** you are given a build with one mismatched field and find it.
- **Optional, needs you:** open a draft pull request now, so the native library is tested on arm64 early.

### M3: Database and migrations

- **Build:** `TrustGraph.Infrastructure` (EF mapping), `TrustGraph.Cli migrate`, migrations for the reference schema, sessions (D2), Data Protection keys and a read-only group role `tg_graph`; `deploy/compose/backend-test.yml`; CI job for the database tests.
- **Database credentials:** `tg_api` and `tg_graph` cannot sign in. `migrate` creates one login role per service and sets its password from a secret file, every run, so it also works on an existing or external PostgreSQL. It runs as a `migrator` role that owns the database and may create roles. In Compose an init script creates `migrator` and Keycloak's database on an empty volume; elsewhere the operator runs the same documented SQL once.
- **Tests first:** `invariants_test.sql` and the concurrency test pass on the migrated database (they run in the PostgreSQL image, as now); `001_core.sql` is frozen once it is a migration, held by a checksum test; a model change without a migration fails a test; running `migrate` twice changes nothing; the `graph` role cannot write; **E1:** 2^128 and 2^256-1 round-trip as `BigInteger`, or we use raw Npgsql for that column.
- **Done when:** `docker compose -f deploy/compose/backend-test.yml run --rm backend-tests` and the existing SQL tests pass against PostgreSQL 18.
- **To confirm first:** how EF Core 10 treats its model snapshot with a hand-written first migration.
- **Concepts:** migrations, least-privilege roles, mapping exact numbers.

### M4: Graph worker

- **Build:** `TrustGraph.GraphWorker` serving `GetStatus` from `platform_state`, `stream_heads` and the engine. With no applier, `appliedVersion` is truthfully 0, so the worker is ready only while every head is 0. gRPC on a cleartext HTTP/2 port, health on a separate HTTP/1.1 port. Service token compared in constant time, current and previous accepted. The other RPCs answer `UNIMPLEMENTED`.
- **Tests first:** no, wrong and previous token; unreachable database gives `UNAVAILABLE`; applied version behind head gives not ready; **E2:** both ports behave as expected.
- **Done when:** the tests pass with a real worker process.
- **Concepts:** gRPC, deadlines, token rotation, liveness against readiness.

### M5: API core

- **Build:** `TrustGraph.Api` with bearer tokens, role policies, both endpoints, idempotency with RFC 8785 request hashes, Problem Details with trace ID, body-size and rate limits, health endpoints added to the OpenAPI file and its checks. `GRAPH_GRPC_ADDRESS` stays a full URL; its host and port become the `dns:///` target used for round-robin. CI job for the API tests.
- **Tests first:** 401 and 403 for every endpoint and role; repeated key; reused key with a different body; concurrent identical requests give one entity; request hashes and `watermarkToken` match `contracts/vectors/hashes.json`; **E3, first half:** a running worker that *answers* `UNAVAILABLE` is retried. Canonical JSON is written here, with no new package.
- **Done when:** the role matrix and integration tests pass.
- **Concepts:** authentication against authorization, idempotency, canonical JSON, client-side load balancing.

### M6: Browser sign-in

- **Build:** OIDC code flow with PKCE, `__Host-session` cookie, server-side sessions, antiforgery and Origin check, Data Protection keys in PostgreSQL encrypted with a certificate, the sign-in and session endpoints added to the OpenAPI file and its checks.
- **Tests first:** POST without a token, with another session's token and from a foreign origin are rejected; bearer requests need no antiforgery token; an expired or signed-out session is refused; `/api` answers 401 and never redirects; keys survive a restart.
- **Done when:** the tests pass against a test identity provider in process.
- **Concepts:** OIDC, PKCE, cookies, CSRF, key rings.

### M7: Images and Compose

- **Build:** multi-stage Dockerfiles; `deploy/compose/compose.yml` with `caddy`, `migrate`, `api`, `graph`, `postgres`, `keycloak`; secret generation script; health checks, memory limits, private networks; an end-to-end script using a machine client and a browser-style sign-in (a user with the `ingest` role, so CSRF rejection is real), with no new package.
- **To confirm in current documentation first:** Keycloak's host name settings behind a proxy, so browser and `api` agree on the issuer; role and audience claims; file-secret permissions for non-root users; how the realm import takes client secrets and user passwords from generated secrets, so the committed realm file holds none.
- **Done when:** from a fresh clone, the secrets script then `docker compose up -d --wait` succeeds, the end-to-end script passes, and with two `graph` replicas, one unable to answer, requests still succeed (**E3, second half**: real DNS round-robin).
- **Licensing:** image labels carry the proprietary licence; third-party notices are written before any image is distributed.
- **Concepts:** multi-stage builds, TLS with a local authority, forwarded headers, secrets.

### M8: CI, scans and phase report

- **Build:** a Compose end-to-end CI run on amd64 and arm64; NuGet vulnerability check and locked restore; Trivy and Syft; code analysis as in F9; threat model update; Phase 1 report and walkthrough.
- **Done when:** every job passes on GitHub.
- **Needs you:** CI runs only on pull requests and on `main`, so **arm64 can only be proven after you push and open a pull request**. It will not be claimed from emulation.
- **Concepts:** supply-chain security, software bills of materials, reproducible builds.

## 7. New dependencies

Approving the plan approves these and nothing else (the SDK and PostgreSQL images are already pinned from Phase 0). .NET stays on 10 LTS, not the newer 11. Request hashing and the sign-in script use no new package.

| Dependency | Version | Purpose |
|---|---|---|
| `Npgsql.EntityFrameworkCore.PostgreSQL` (brings EF Core and Npgsql) | 10.0.4 | database access |
| `Microsoft.EntityFrameworkCore.Design` (build time only), EF Core pinned to match | 10.0.16 | writing migrations |
| `dotnet-ef` (local tool) | 10.0.16 | writing migrations |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | 10.0.16 | browser sign-in |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | 10.0.16 | machine clients |
| `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` | 10.0.16 | cookie keys in PostgreSQL |
| `Grpc.AspNetCore`, `Grpc.Net.ClientFactory` | 2.85.0 | internal calls |
| `Grpc.Tools`, `Google.Protobuf` | 2.86.0, 3.37.1 | code from the `.proto` |
| `xunit.v3`, `xunit.runner.visualstudio` | 4.0.4, 4.0.2 | tests |
| `Microsoft.NET.Test.Sdk`, `Microsoft.AspNetCore.Mvc.Testing` | 18.13.0, 10.0.16 | test host |
| GoogleTest | 1.18.0, downloaded and checked by SHA-256 | C++ tests |
| Images: Keycloak, Caddy | 26.8, 2.11, pinned by digest | identity provider, TLS proxy |
| Image: `aspnet:10.0-noble` | pinned by digest | runtime for `api`, `graph`, `migrate` |
| Trivy, Syft | pinned by checksum in M8 | image scan, bill of materials |

## 8. Risks

| Risk | Response |
|---|---|
| Docker inside WSL currently fails with an input/output error | Restart Docker Desktop before M1 |
| Full Compose stack on a 7.4 GiB Docker host | Memory limits; measure in M7 |
| OIDC behind a proxy inside Compose | Confirm settings before M7; end-to-end test |
| Newest package releases are very recent | Lock files; step back a patch if one misbehaves |

## 9. Requirements added at approval

| Requirement | How it is met | Where |
|---|---|---|
| Verify versions, compatibility, checksums and image digests before adopting | Each new dependency is checked at its source; downloads carry a SHA-256 and images a digest | every milestone |
| Do not advertise full ABI compliance | A partial library reports 0.1; a test compares the version with the exported functions ([ADR 0035](../adr/0035-phase-1-baseline-changes.md)) | M1 |
| Prove an authenticated request runs native code | The worker calls the engine on every status request and logs the figures it returns with the request's trace ID; the end-to-end test reads them, then swaps in a failing library and expects the same request to fail | M4, M7 |
| Browser users and machine clients have separate identities | Keys are scoped by authentication type, issuer and subject; tests for cross-user collisions and concurrent retries | M5 |
| Test token validation | Bad signature, expired, wrong issuer, wrong audience | M5 |
| Test authentication, CSRF and session expiry | Positive, negative and boundary cases | M5, M6 |
| Test migrations | Fresh install, repeated run, and upgrade of a database that already holds data | M3 |
| RFC 8785 | The RFC's own test cases and the contract vectors, including duplicate properties (rejected) and Unicode | M5 |
| gRPC recovery | A retry reaches a healthy worker within the request's deadline; a call that has already started answering is not retried | M4, M5, M7 |
| Data Protection keys | A test reads the stored key and finds it encrypted | M6 |
| Breaking-change checks for OpenAPI and event schemas | Published event schema files are frozen, checked with no new dependency; the OpenAPI checker is proposed for approval at the M4 review | before the first OpenAPI change, M5 |
| Clarify idempotency for sign-in endpoints | They take no key ([ADR 0035](../adr/0035-phase-1-baseline-changes.md), decision 4) | done |
| Explain each milestone | A note in `docs/phases/milestones/`: what, why, how, files, concepts, commands, results, limitations | every milestone |
| Final acceptance report | Reproducible evidence, outstanding issues, security findings, amd64 and arm64 status | M8 |
| No silent skips; no externally dependent criterion marked done without evidence | Tests fail when something they need is missing; GitHub and arm64 results are recorded only once seen | every milestone |
