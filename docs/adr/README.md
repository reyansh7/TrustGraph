# Architecture decision records

Each record says what was decided, why, what was rejected and what would change the decision. The [architecture](../architecture/trust-graph-v1.2.md) calls them "ADR 001" to "ADR 018"; those are records 0001 to 0018. Records 0019 to 0028 are the Phase 0 choices.

## Reading them

- Records 0001 to 0018 restate approved decisions. The architecture mostly names the rejected alternatives without saying why, so many "Why not" reasons are new here. Challenge them.
- Every "Reverse this if" line is a first draft for the reviewers to sharpen.
- Records 0029 to 0034 were found while completing Phase 0. One developer approved them on 22 December 2026. The second developer's approval is still needed, as it is for any change to the architecture.
- Record 0035 holds the Phase 1 changes to the baseline, and record 0036 changes the licence. Both need the second developer too.

The **Evidence** column uses four labels:

| Label | Meaning |
|---|---|
| Verified | checked at a primary source, or already running |
| Assumption | taken as true, not tested |
| Hypothesis | must be tested; the record names the phase |
| Judgement | a way of working, chosen by argument rather than measurement |

E1 to E10 are the experiments in architecture §23. H1 to H8 are the handover tests in §17.

## Changing a decision

Do not rewrite an accepted record. Add a new one with the next number that says which record it supersedes, and change only the old record's status line. A change to the architecture baseline needs both developers' approval.

## Records

| No. | Decision | Evidence |
|---|---|---|
| [0001](0001-cpp-engine-behind-c-abi.md) | C++20 engine behind a C ABI | Hypothesis (E5, E6), tested in Phase 2 |
| [0002](0002-modular-monolith-split-by-trust.md) | .NET modular monolith, roles split by trust | Assumption |
| [0003](0003-postgresql-authoritative-event-log.md) | PostgreSQL is authoritative, with a gapless event log | Hypothesis (E8), tested in Phase 3 |
| [0004](0004-streams-and-watermark-vector.md) | Three streams, with state named by a watermark vector | Assumption |
| [0005](0005-apply-schedule-evaluate-positions.md) | Separate apply, schedule and evaluate positions | Hypothesis, tested in Phases 3 and 4 |
| [0006](0006-leases-with-fencing-tokens.md) | Leases with fencing tokens in PostgreSQL | PostgreSQL locking and clock behaviour verified in its documentation. The protocol is a hypothesis, tested in Phase 3 |
| [0007](0007-visibility-intervals.md) | Visibility intervals and as-of queries | Hypothesis, tested in Phase 2 |
| [0008](0008-assets-and-amount-width.md) | Asset registry, 256-bit amounts stored and 128-bit in the engine | ERC-20 amounts verified as uint256. The .NET mapping (E1) is tested in Phase 1 |
| [0009](0009-immutable-result-handles.md) | The C interface returns immutable result handles | Assumption |
| [0010](0010-grpc-with-service-token.md) | gRPC internally, with a rotatable service token | Hypothesis (E2, E3), tested in Phase 1 and Phase 3 |
| [0011](0011-cookie-sessions-and-bearer-tokens.md) | Cookie sessions for browsers, bearer tokens for machines | Assumption |
| [0012](0012-rules-in-csharp-with-json-parameters.md) | Rules are C# with versioned JSON parameters | Assumption |
| [0013](0013-work-budgets-not-deadlines.md) | Evaluation is bounded by work budgets, not time | Hypothesis (E9), tested in Phase 4 |
| [0014](0014-watchlist-ingestion-with-coverage.md) | Watchlist chain ingestion with recorded coverage | Assumption. Provider support (E10) is tested in Phase C1 |
| [0015](0015-merkle-log-checkpoints-anchors.md) | One Merkle log, signed checkpoints, then on-chain anchors | RFC 9162 hashing and proofs verified |
| [0016](0016-signing-keys-only-in-integrity.md) | Signing keys live only in the integrity process | Assumption |
| [0017](0017-compose-reference-deployment.md) | Docker Compose is the reference deployment | Assumption. Rolling the graph worker (E4) is tested in Phase 3; memory fit in Phase 7 |
| [0018](0018-readers-ship-before-writers.md) | Readers ship before writers | Assumption. Rollback is tested in Phase 3 (H7) |
| [0019](0019-contract-first.md) | Contracts before implementation | Judgement |
| [0020](0020-dev-container-ubuntu-24-04.md) | Dev container on Ubuntu 24.04 | Built and checked in CI on amd64 and ARM64 |
| [0021](0021-one-repository-on-linux-filesystem.md) | One repository, on a Linux filesystem | In use since M0 |
| [0022](0022-public-repository.md) | Public repository under Apache-2.0 (licence replaced by 0036) | Free branch protection on public repositories verified. ARM64 CI runs |
| [0023](0023-trunk-based-flow.md) | Short-lived branches off main | Judgement. Branch protection is intended and not yet confirmed as set up |
| [0024](0024-narrow-c-abi.md) | A narrow C interface to the engine | Judgement. The header is compiled and checked from M4 |
| [0025](0025-fixtures-are-events-plus-answers.md) | Fixtures are events plus expected answers | Judgement. Fixtures are executed from Phase 2 |
| [0026](0026-reference-ddl-with-invariant-tests.md) | A reference database definition with invariant tests | Judgement. Tested against PostgreSQL from M5 |
| [0027](0027-hand-written-openapi-and-protobuf.md) | Hand-written OpenAPI and protobuf | Judgement. The comparison test starts in Phase 1 |
| [0028](0028-python-for-contract-checks.md) | Python for contract checks | Tools installed in the dev container |
| [0029](0029-path-tie-break.md) | Paths are compared from their last edge backwards | Verified on random graphs; repeat in Phase 2 |
| [0030](0030-events-are-self-contained.md) | Every event can be replayed on its own | Judgement. Tested in Phase 3 |
| [0031](0031-strict-wire-formats.md) | One accepted form per value, a key on every POST | Judgement |
| [0032](0032-database-enforces-history.md) | The database enforces history and reversal rules | Verified on PostgreSQL 18.7 |
| [0033](0033-abi-completion.md) | Completing the engine interface | Header compiled; behaviour from Phase 2 |
| [0034](0034-proof-of-age-before-anchors.md) | Proof of age for checkpoints before anchors exist | Judgement |
| [0035](0035-phase-1-baseline-changes.md) | Phase 1: sign-in endpoints, early migrations, key scope, partial engine version, worker lookup, trusted proxy, proxy built from source | Judgement. Tested as each is built |
| [0036](0036-proprietary-licence.md) | Proprietary licence, repository stays public | GitHub and CodeQL terms read |
