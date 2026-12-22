# Phase 0 report

22 December 2026.

**State: implementation ready for review. Phase 0 is not complete.** The remaining acceptance criteria need commits, GitHub, a second machine and both developers.

## 1. What Phase 0 produced

Agreed meaning, written so that a machine can check it. No product code.

| Milestone | Produced | Checked by |
|---|---|---|
| [M0](milestones/m0.md) | dev container, CI shell, secret scan | `toolchain`, `secrets`, `workflows` |
| [M1](milestones/m1.md) | 28 decision records | reading |
| [M2](milestones/m2.md) | graph semantics, data representation, hash vectors | `contracts` |
| [M3](milestones/m3.md) | event envelope, 13 fixtures, 33 invalid fixtures, checker | `contracts` |
| [M4](milestones/m4.md) | engine C ABI header and its rules | `abi` |
| [M5](milestones/m5.md) | ledger schema, database-enforced invariants | `sql` |
| [M6](milestones/m6.md) | 8 event types, 11 REST operations, gRPC service | `contracts`, `proto` |
| [M7](milestones/m7.md) | processing state diagrams, 20 threats | reading |

## 2. Walkthrough

Follow one transfer through the contracts. Read in this order.

1. **Request.** `POST /api/v1/transfers` with an `Idempotency-Key` ([OpenAPI](../../contracts/openapi/trustgraph.v1.yaml)). The amount is a string of base units, because a JSON number cannot hold 2^256.
2. **Write.** One transaction: receipt, key, transfer, then lock the stream head, assign the next version, add the visibility interval and the event ([data representation §7](../architecture/data-representation.md), [`001_core.sql`](../../contracts/sql/001_core.sql)). The lock comes last so writers wait for as short a time as possible.
3. **Event.** `TransferRecorded` carries everything the graph needs ([envelope](../../contracts/events/envelope.schema.json)), so replaying the log and loading the tables give the same graph.
4. **Apply.** `graph` turns the event into a `tg_batch` ([`tg.h`](../../engine/include/trustgraph/tg.h), [`abi.md`](../../contracts/abi/abi.md)). The engine only ever sees 16-byte IDs, two 64-bit amount halves and versions.
5. **Query.** A view names one version per stream. An edge is visible when its interval contains that version. This is why a past result can be reproduced ([graph semantics](../architecture/graph-semantics.md)).
6. **Answer.** REST or gRPC returns the watermark used, and says whether the answer is stale, truncated or incomplete. Unavailable is an error, never an empty graph.
7. **Evaluate (Phase 4).** The scheduler marks accounts dirty; the evaluator commits results and `done_gen` together ([processing](../architecture/processing.md)).

### Ideas worth being able to explain

| Idea | Where to see it fail |
|---|---|
| A gapless version needs a locked row, not a sequence | `concurrency_test.sh COMMIT` |
| Constraints guard history better than application code | drop `visibility_one_open` and run `sql` |
| Equal timestamps from different sources have no order | fixture F03 |
| A view recorded before a stream had data stays answerable | fixture F13 |
| Unnamed padding breaks an ABI silently | remove `tg_edge.reserved0` and compile |
| A renumbered protobuf field changes what bytes mean | `buf_breaking.sh` |

## 3. Decisions made while completing Phase 0

All 34 records are approved by one developer, with the second developer's review pending. These six were made while completing M2 to M7 and approved on 22 December 2026:

| Record | In one line |
|---|---|
| [0029](../adr/0029-path-tie-break.md) | equal-length paths are compared from the last edge backwards |
| [0030](../adr/0030-events-are-self-contained.md) | a correction is one event carrying the whole replacement |
| [0031](../adr/0031-strict-wire-formats.md) | one accepted form per value, a key on every `POST` |
| [0032](../adr/0032-database-enforces-history.md) | the database enforces versions, intervals and reversals |
| [0033](../adr/0033-abi-completion.md) | constants and rules the planned header lacked |
| [0034](../adr/0034-proof-of-age-before-anchors.md) | what proves a checkpoint is old before anchors exist |

### Where the work differs from the Phase 0 plan

The rows marked "here" are in no record and have not been approved separately.

| Difference | Recorded in |
|---|---|
| Shortest-path ties are broken differently | 0029 |
| `RelationshipSuperseded` carries the replacement, not two IDs; relationship events also carry `sourceSystem` and `evidenceRef` | 0030 |
| Triggers enforce reversal rules the plan left to Phase 2; an epoch table; a receipt may lack an event for an import; only successes are stored per key | 0032 |
| A stream at version 0 is not held, even with a load mark | 0033 |
| Accounts and reversals answer `200` to the same external ID and content, as transfers do | here |
| Creating a relationship also returns a `receiptId` | here |
| A batch answers `202` with IDs only; counts are on the receipt | here |
| `entities` has an `ingested_by` column | here |
| Compatibility is checked against the pull request's base, not always `main` | here |
| Deliberate-failure exercises ran in throwaway copies, not scratch branches, because you control branches | here |

## 4. Verification

Run on a fresh copy of the tracked and new files, on one Windows machine (WSL2, amd64). Nothing has run on GitHub.

| Check | Result | Shown to fail by |
|---|---|---|
| Secret scan, history and new files | no leaks | a canary value |
| `actionlint` | clean | a broken workflow |
| Toolchain check and its tests | pass | running it on the bare host |
| Contract tests | 44 pass | most were run before what they check existed; two that passed on their first run were then broken on purpose and failed |
| Fixtures | 13 valid, 0 errors; 33 invalid, 33 errors | the invalid set |
| OpenAPI | 0 problems | mutated copies in the tests |
| ABI header, gcc and clang, C11 and C++20 | compiles without padding | wrong sizes and offsets (M4) |
| ABI layout for aarch64 | checked by cross-compilation only | |
| Protobuf lint, format, build | clean | a renumbered field in a throwaway repository |
| Protobuf compatibility against `main` | skipped: `main` holds no proto yet | |
| SQL invariants and concurrency | 30 numbered rules hold | 13 rules removed one at a time, and a commit in place of a rollback |
| State diagrams | all 6 render | |

The dev container image was rebuilt from Docker's cache, not from nothing.

Fixture answers were also compared with a brute-force evaluator written for this work (92 queries, no disagreements). It is **not in the repository**, so you cannot rerun it. The Phase 2 reference graph takes that role.

The secret scan first failed on a test vector stored under the key `token`. The key was renamed; the scanner's rules were not changed.

## 5. Limitations

- **No compatibility check for OpenAPI or event schemas.** The architecture says breaking contract changes fail CI; only protobuf does today. A checker is a new dependency, so it needs your approval. Decide before Phase 1 has its first client.
- arm64 has not executed anything. The CI matrix is the first real run.
- Nothing implements the contracts, so none of the runtime behaviour or performance is tested.
- The SQL covers the ledger write path only. Chain, risk, case, audit and integrity tables come later.
- Python packages are pinned by version, not hash. Dev container system packages are not pinned.
- The threat model and the invariants were written and checked by the same hand.
- Three processing questions are left to Phases 3 and 4 ([list](../architecture/processing.md#limits-and-open-questions)).
- `.github/CODEOWNERS` lacks the second developer.

## 6. Acceptance criteria

| Criterion | State | Who |
|---|---|---|
| All CI jobs pass on `main`, amd64 and arm64 | **not met**: nothing committed or pushed | you |
| A clean clone passes every check on both machines | **not met** | both |
| Each check has been seen to fail once | met locally; not yet on GitHub | you: one deliberately broken pull request |
| Decision records signed by both; threat model reviewed | **not met**: one signature on all records; threat model not reviewed | both |
| No open ambiguity in graph semantics or data representation | none known; needs a second reader | both |
| Shared-understanding check passed; hours recorded | **not met** | both |

Also from M8: make every CI job a required check, do the planted-error exercise, write [phase-0-notes.md](phase-0-notes.md), tag `phase-0`.

## 7. Committing the work

You control every commit. If you want one per milestone, these are the files. Only the final state is known to pass every check.

| Group | Files |
|---|---|
| M2 | `docs/architecture/{graph-semantics,data-representation}.md`, `contracts/vectors/`, `tools/contracts/canonical.py`, `tools/contracts/tests/test_vectors.py`, `docs/adr/00{29,30,31}-*`, `docs/phases/milestones/{m1,m2}.md` |
| M3 | `contracts/events/` (not `examples/`), `contracts/fixtures/`, `tools/contracts/check_fixtures.py`, `tools/contracts/tests/test_check_fixtures.py`, `milestones/m3.md` |
| M4 | `.clang-format`, `engine/`, `contracts/abi/`, `docs/adr/0033-*`, `milestones/m4.md` |
| M5 | `contracts/sql/`, `deploy/`, `docs/adr/0032-*`, `milestones/m5.md` |
| M6 | `contracts/{openapi,proto}/`, `contracts/events/examples/`, `tools/contracts/{check_openapi.py,buf_breaking.sh}`, `tools/contracts/tests/test_{events,openapi,consistency}.py`, `milestones/m6.md` |
| M7 | `docs/architecture/processing.md`, `docs/threat-model/`, `docs/adr/0034-*`, `milestones/m7.md` |
| M8 | `.github/workflows/ci.yml`, `docs/adr/README.md`, `README.md`, `CLAUDE.md`, `docs/phases/{phase-0-report,phase-0-notes}.md`, `milestones/m8.md` |

`CLAUDE.md` is part of the approved plan and would be public. Leave it out if you prefer.

## 8. Readiness for Phase 1

**Ready to review, not ready to start.** Before Phase 1:

1. Commit, push and get every job green on both architectures.
2. The second developer approves or changes records 0029 to 0034.
3. The second developer reviews the contracts.
4. Decide on the OpenAPI and event compatibility check.

Phase 1 then needs its own approved plan, including the new dependencies (ASP.NET Core packages, an OIDC server, a C++ test framework) and experiments E1 to E3.
