# Phase 1 acceptance report

**Status: built and verified locally on amd64; acceptance pending.** 23 December 2026.

It is not accepted because: nothing has run on GitHub, arm64 has never run, the second developer has not reviewed it, and [approvals](#approvals) are outstanding. Nothing is committed. [Unresolved risks](#unresolved-risks) are listed once, below.

**Public deployment is blocked**: the database and identity provider images have [known vulnerabilities](../threat-model/threat-model.md#blocking-public-deployment).

## What was built

An authenticated request now goes through every layer: Caddy, the .NET API, PostgreSQL, a gRPC graph worker and the C++ engine. People sign in through Keycloak; programs use bearer tokens.

| Milestone | Delivers | Note |
|---|---|---|
| M1 | C++ engine library, five functions of the ABI | [p1-m1](milestones/p1-m1.md) |
| M2 | .NET solution, native interop, layout check at startup | [p1-m2](milestones/p1-m2.md) |
| M3 | database, migrations, a login per service | [p1-m3](milestones/p1-m3.md) |
| M4 | gRPC graph worker | [p1-m4](milestones/p1-m4.md) |
| M5 | API: tokens, roles, idempotency, errors, limits | [p1-m5](milestones/p1-m5.md) |
| M6 | browser sign-in, sessions, forged-request protection | [p1-m6](milestones/p1-m6.md) |
| M7 | images, Compose stack, end-to-end checks | [p1-m7](milestones/p1-m7.md) |
| M8 | CI jobs, scans, threat model | [p1-m8](milestones/p1-m8.md) |

No financial data reaches the graph in this phase, and nothing from Phase 2 or 3 was built.

## Evidence

All on the same code, amd64, after the last change.

| Check | Result |
|---|---|
| Only the files git would commit, built from nothing (before Caddy's licence text was added beside its `main.go`) | 213 .NET tests passed, 0 failed, 0 skipped, on real PostgreSQL and the native library; `e2e.py --failures` 54 of 54 |
| Engine tests with gcc, clang and AddressSanitizer with UBSan | 23 of 23 each |
| Contract tests | 56 passed |
| Fixtures, OpenAPI, ABI header, protobuf, SQL invariants and concurrency | passed |
| Compatibility of OpenAPI, events and protobuf with `HEAD` | no incompatible change |
| The same against `origin/main` | **skipped by the check**: `main` holds no contracts yet, so a pull request to it compares nothing until Phase 0 lands |
| actionlint, gitleaks over the working tree | no problem, no leak |
| Image scan (`scan-images.sh`) | passed: no high or critical finding in our four images, with or without a fix; govulncheck finds nothing in the proxy |
| The same scan on the official Caddy image | fails, as it should |
| Proxy built twice without cache | identical binary |
| Proxy image for arm64 | built and scanned on amd64, **never run** |

Reproduce, from the clone:

```bash
docker compose -f deploy/compose/backend-test.yml run --rm --build tests
deploy/compose/init-secrets.sh
docker compose -f deploy/compose/compose.yml up -d --build --wait
python3 tools/e2e/e2e.py --failures
```

For the scan, see [M8](milestones/p1-m8.md). The other checks are the steps of `.github/workflows/ci.yml`.

The experiments the architecture puts in Phase 1:

| Experiment | Result |
|---|---|
| E1, `numeric(78,0)` as `BigInteger` | holds ([M3](milestones/p1-m3.md)) |
| E2, cleartext gRPC on its own port | holds ([M4](milestones/p1-m4.md)) |
| E3, a retry reaches another worker on `UNAVAILABLE` | holds for this phase: with one of two workers failing, 20 of 20 requests answered `200` and the failing one was asked (`e2e.py --failures`). Handover is Phase 3 |

## The proxy findings

The official Caddy image had eight high findings with a fix, and a ninth without one that the scan gate did not show. All nine are gone: Caddy v2.11.9 is now built here with Go 1.27.5 and newer libraries. A newer Go alone left three. Each CVE, its versions and whether this configuration was exposed are in [caddy-vulnerabilities.md](../threat-model/caddy-vulnerabilities.md). The price is that patching Caddy is now our job, and that some libraries are newer than the set Caddy tests with (its own tests give the same result with both).

Bills of materials for the four images, and for the arm64 proxy, are produced by `scan-images.sh`. CI keeps them only as text in the log.

## The approval requirements

| Requirement | Evidence | State |
|---|---|---|
| Verify versions, checksums, digests | NuGet lock files with hashes; image digests, all five with linux/arm64; SHA-256 for each downloaded tool | met; release signatures not verified |
| No false ABI compliance | the library reports 0.1; `version_test.cpp`; `The_built_library_passes_the_version_and_layout_check` | met |
| Authenticated request runs native code | e2e finds the client's trace ID in the worker's log of the engine call; a failing native library gives 503 | met |
| Authentication | `A_token_that_cannot_be_trusted_is_refused` (signature, expiry, issuer, audience and more) | met |
| Authorization | `Every_endpoint_says_who_may_call_it`, `Each_operation_needs_its_own_role`, `The_role_is_needed_however_one_signs_in` | met |
| CSRF | `A_forged_request_is_refused_and_changes_nothing`, `Sign_out_cannot_be_forged`, `A_token_does_not_outlive_its_session` | met |
| Session expiry | `An_idle_session_ends_after_half_an_hour`, `Activity_does_not_extend_a_session_past_its_lifetime` | met |
| Idempotency, including other users and concurrency | `A_reused_key_with_another_body_is_a_conflict`, `A_key_belongs_to_the_principal_who_used_it`, `Identical_requests_at_the_same_time_create_one_entity` | met |
| Migrations: fresh, repeated, upgrade | `MigrationTests` | met |
| gRPC recovery | `A_worker_that_answers_unavailable_is_asked_again`, `A_worker_that_does_not_answer_is_cut_off_at_the_deadline`, `A_call_the_worker_has_started_to_answer_is_not_repeated`; e2e retry to another worker | met |
| Canonical hashing, RFC and contract vectors, duplicates, Unicode | `CanonicalJsonTests` | met |
| Idempotency of sign-in endpoints | ADR 0035 decision 4 | **awaits your approval** |
| OpenAPI and event breaking-change checks | `check_compatibility.py` and its tests; no new dependency | met locally, not run on GitHub |
| Real PostgreSQL, native library, Keycloak, containers | backend tests and e2e | met |
| Positive, negative, boundary, failure and regression tests; no silent skip | as above; 0 skipped | met |
| Data Protection keys encrypted | `Sessions_survive_a_restart_but_not_the_loss_of_the_certificate`, `The_database_holds_neither_the_cookie_nor_a_readable_ticket` | met |
| ADR, architecture and threat model | ADR 0035, threat model; the frozen architecture is unchanged | ADR awaits approval |
| Phase 0 contracts and tests preserved | every Phase 0 CI step passes locally | met locally |
| Phase 0 items tracked separately | [phase-0-outstanding.md](phase-0-outstanding.md) | met |
| amd64 and arm64 | amd64 here; the arm64 proxy image only built and scanned | **arm64 not verified** |

## How far the tests can be trusted

A test that has never failed may not be able to. What the records show:

| Tests | Seen to fail? |
|---|---|
| M1, engine | yes: written first, 21 of 23 failed against a skeleton |
| M2 and M3, interop and database | **no record**, apart from one fault an M2 test caught |
| M4, M5, M6, worker, API and sign-in | not run before the code. Instead 5, 10 and 14 rules were removed one at a time and a test had to fail. One sign-in rule had no test, which was added |
| Fixes from the first security review | yes: three tests and three end-to-end checks failed first |
| Fixes from the second review | yes: three .NET tests and four end-to-end checks failed first. The new probes of Keycloak paths already passed: they guard, they found nothing |

Problems seen while testing:

| Seen | What happened |
|---|---|
| **Twice, under load** | a call for graph status answered `503` instead of `200`. The first was a gRPC deadline error. The second's log was not captured, so **its cause is not known**. Three full runs afterwards, and runs of that class on less than one CPU, did not reproduce it. A test in that class now prints the API's log when it happens |
| Once | a test could not bind its port. Fixed |

## Security reviews

Two read-only reviews by a separate agent, which read code and ran nothing. Neither found a critical or high issue.

**First**, after M8: 1 medium, 5 low.

| # | Severity | Finding | State |
|---|---|---|---|
| 1 | medium | unlimited database work through `/health/ready` | fixed, tested |
| 2 | low | requests over the limit still cost session reads and writes | fixed, tested |
| 3 | low | Keycloak administration published | fixed, tested |
| 4 | low | database passwords in process arguments and possibly the log | fixed; no test forces the failing statement |
| 5 | low | any database login could connect | fixed, tested |
| 6 | low | deployed upstream images not scanned; Python packages not pinned by hash | scan added; **hashes open** |

**Second**, of the Caddy build and the fixes above: 1 medium, 11 low. It then rechecked the fixes: the medium one is closed, and it raised 3 small ones, all fixed.

| # | Severity | Finding | State |
|---|---|---|---|
| 1 | medium | `/health/...` skipped both limits while a session cookie still cost a read and a write | fixed, tested |
| 2, 12 | low | a new built image would escape the scan; a failed image listing was ignored | fixed |
| 3 | low | no scheduled scan, and branch protection is not set | scan **deferred** (R9); protection **open** (R10) |
| 4 | low | the proxy's file system was writable | fixed, tested |
| 5 | low | the decision record did not yet match the build | fixed |
| 6 | low | IPv6 callers could rotate addresses; behind NAT all share one limit | IPv6 fixed, tested; **sharing open** (R4) |
| 7 | low | Keycloak path filter relies on Keycloak for `..;` | probes added, all refused |
| 8 | low | `X-Forwarded-Prefix` and `-Port` from callers reached Keycloak; at least one changed an address in its metadata, though not the sign-in address | fixed, tested |
| 9 | low | more of the realm published than sign-in needs; `admin-cli` accepted a password | confirmed, fixed, tested |
| 10 | low | closing the database could silently do nothing | fixed, tested |
| 11 | low | a missing password file did not stop initialisation | fixed, checked by hand |

The reviewer did not look at the test projects (first review), the engine, the graph worker, `.devcontainer`, `tools/contracts`, `go.sum` in full or any version against advisories.

## Unresolved risks

"Owner" is the repository owner; "second" is the second developer. None of these is accepted as a risk unless the table says so.

| ID | Risk | Blocks | Owner | Revisit |
|---|---|---|---|---|
| R1 | `postgres:18` Debian packages: 81 high and 1 critical finding (26 CVEs), no fix. Reachability not assessed | public deployment | both | each new image |
| R2 | `gosu` in `postgres:18`: 29 high, 1 critical, including CVE-2025-68121. Fixes exist, the image does not have them | public deployment | both | each new image |
| R3 | `keycloak:26.8`: 7 high findings (2 CVEs), no fix. Reachability not assessed | public deployment | both | each new image |
| R4 | The limit on callers without a token is by address. Behind Docker's published ports or a NAT many may share it, so one could use it up for all. Not measured | public deployment | owner | before deployment |
| R5 | No TLS between services, including the fetch of token-signing keys (threat T24). Accepted for one host by the architecture | crossing hosts | both | before a second host |
| R6 | Certificates come from a local authority; there is no domain | public deployment | owner | before deployment |
| R7 | One host, one copy of each service, no backups | real data | both | Phase 7 |
| R8 | arm64 has never run; only the proxy image was built and scanned for it | acceptance | owner | first pull request |
| R9 | **Scheduled vulnerability scans: deferred by the repository owner on 23 December 2026.** A new advisory shows only when CI next runs, on a pull request or a push to `main` | nothing now | owner | suggested: before public deployment |
| R10 | `main` is not protected and no CI job is required | Phase 0 acceptance | owner | with the Phase 0 merge |
| R11 | The new CI jobs have never run on GitHub, and the contract comparison against `main` was skipped | acceptance | owner | first pull request |
| R12 | A graph status call answered `503` twice under load; the second cause is unknown | nothing now | owner | if CI shows it |
| R13 | Caddy is now ours to patch. Nothing updates its `go.mod`, and its libraries are newer than the set Caddy tests with | nothing now | owner | each Caddy release or advisory |
| R14 | No security scanner reads our source (CodeQL dropped, F9). C++ has no static analysis beyond warnings, no fuzzing, no thread sanitizer | nothing now | both | Phase 2 |
| R15 | No person has reviewed the code. The automated security reviewer did not read the engine, the graph worker, `.devcontainer`, `tools/contracts` or all of `go.sum` | acceptance | second | at review |
| R16 | M2 and M3 tests have no record of failing without the code | nothing now | second | at review |
| R17 | Checked by hand or not at all: the password-change failure path, the missing-password-file stop, renewal of the intermediate and root certificates | nothing now | owner | Phase 7 |
| R18 | Behaviour and memory under load are unmeasured | public deployment | owner | Phase 7 |
| R19 | No real web browser has been used, only a scripted client | nothing now | both | Phase 6 |
| R20 | A role removed at the identity provider lasts until the session ends, at most 8 hours | nothing now | both | Phase 5 |
| R21 | Changing the Data Protection certificate signs everyone out; rotating the service token needs a restart | nothing now | owner | Phase 7 |
| R22 | Supply chain: Python packages pinned by version and not hash, dev container system packages not pinned, Trivy and Syft checked by checksum and not signature | nothing now | owner | Phase 7 |
| R23 | Third-party notices are not written | distributing images | owner | before distribution |
| R24 | `LICENSE` at `126d746`, the last commit, is Apache-2.0. Phase 1 code pushed before the licence commit would be offered under it | **every Phase 1 commit** | both | before committing |

Smaller limits are in the milestone notes: idempotency keys are never removed ([M5](milestones/p1-m5.md)), every browser request writes a row ([M6](milestones/p1-m6.md)), migration 1 has no way down ([M3](milestones/p1-m3.md)), and only Linux is built ([M1](milestones/p1-m1.md)).

## Approvals

| Item | Repository owner | Second developer |
|---|---|---|
| Decision records 0001 to 0034 | approved | **pending** |
| ADR 0035, decisions 1 to 3 | approved | **pending** |
| ADR 0035, decisions 4 to 8 (8 is building Caddy ourselves) | **pending** | **pending** |
| ADR 0036, the licence | accepted | **written consent pending** |
| Written agreement on ownership of the two developers' work | **pending** | **pending** |
| Phase 1 plan: D1, D2, F1 to F8 | approved | **pending** |
| F9, CodeQL dropped | **pending** | **pending** |
| `actions/upload-artifact`, so CI keeps the bills of materials | **pending** (new dependency) | not asked |
| Phase 0 acceptance ([open items](phase-0-outstanding.md)) | **not complete** | **not complete** |
| Phase 1 learning items: the mismatched-struct exercise, the shared-understanding check, actual hours | **not recorded** | **not recorded** |
| Phase 1 acceptance | **pending** | **pending** |
| Starting Phase 2 | **not approved** | **not approved** |

## Order of what remains

1. The second developer gives **written** consent to the licence. Until then nothing from Phase 1 is committed and pushed (R24).
2. Merge Phase 0 (M2 to M8, `126d746`) into `main` with a merge commit. This can happen at any time.
3. Commit Phase 1, the licence first, then push and open its pull request. Only then do the new CI jobs and arm64 run.
4. The second developer reviews; the approvals above are recorded.
