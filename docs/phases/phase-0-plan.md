# Phase 0 (Contracts and Setup) Implementation Plan

> **Status:** approved on 22 December 2026, with the changes below.

## How this phase is carried out

- **Claude writes** the code, configuration, contracts, documentation and automated tests. **The two developers review, test and study.** This replaces the A and B authoring split below; read A and B as review focus areas.
- **One milestone at a time.** Each ends with notes in `docs/phases/milestones/` covering what was built and why, the concepts, the design decisions, code structure and flow, technologies and patterns, how to test and debug it, and its limits. The next milestone starts only after both developers approve.
- **The developers control Git and GitHub:** commit messages, author identity, branch names, pull requests, worktrees, merges and repository settings. Changes are left uncommitted for review; every `Commit` step, branch name and GitHub settings step below is a suggestion for a developer to carry out. Authors and contributors are the human developers only, with no co-author trailers for any AI tool.
- The repository is [reyansh7/TrustGraph](https://github.com/reyansh7/TrustGraph): public, Apache-2.0, developed in WSL at `~/dev/TrustGraph`. (The licence was replaced on 22 December 2026: [ADR 0036](../adr/0036-proprietary-licence.md).)

**Goal:** agree what every piece of data means, and prove the agreement with machine-checked contracts, before any product code exists.

**Architecture:** contracts first. Graph semantics, the C ABI, the database invariants, events, APIs and fixtures are written as files with automated checks. A dev container makes both machines identical. CI fails when a contract is broken.

**Tech stack:** Git, GitHub Actions, Dev Containers on Ubuntu 24.04, C11 and C++20 headers, PostgreSQL 18, JSON Schema 2020-12, OpenAPI 3.1, Protocol Buffers with Buf, Python 3 for contract checks.

**Spec:** [trust-graph-v1.2.md](../architecture/trust-graph-v1.2.md), frozen.

**Not in Phase 0:** engine code, services, endpoints, authentication, Compose for the product, any Phase 1 work. Forge plays no part: no files, settings or assumptions from it.

## Global Constraints

- Amounts: strings matching `^(0|[1-9][0-9]{0,77})$`, at most 2^256-1, rejected before SQL. No floating point anywhere.
- IDs: UUIDv7 for new records, UUIDv5 for chain records, compared as 16 bytes in RFC 9562 order.
- Time: UTC, microseconds. Stream versions start at 1 and have no gaps.
- Toolchain floors: GCC 13+, CMake 3.28+, .NET 10 SDK, PostgreSQL 18.
- Native code is compiled on the runtime image's distribution (Ubuntu 24.04).
- LF line endings. No secrets in the repository. Actions pinned to commit SHAs, workflow permissions `contents: read`.
- A new dependency needs both developers' approval.
- Hours: A 30, B 30, weeks 1-2 from 28 December 2026.

## Review Focus

Mistakes the contracts are most likely to let through, and the test that pins each:

1. **UUID byte order:** .NET's default `ToByteArray()` is mixed-endian. All layers must order IDs identically (M4, `contracts/vectors/ids.json`).
2. **Amounts just outside the limits** (`2^256`, `"01"`, a JSON number): rejected, never rounded (M3 invalid fixtures, M5 test I5).
3. **A view that omits a stream:** an error, never a silently smaller graph (fixture F07, query 4).
4. **More than six fractional second digits:** rejected, not truncated, or two ordered events could collapse (M3 invalid fixtures).
5. **Same block and same timestamp:** ordered by transaction and log index, never by arrival (fixture F02).

---

## 1. Environment findings (22 December 2026)

| Finding | Consequence |
|---|---|
| The development machine had no .NET SDK, CMake, Ninja or Clang | The dev container supplies the toolchain |
| Its Linux distribution is newer than the Ubuntu 24.04 runtime images | Native code is built in the container, never directly on the host |
| Docker needed WSL integration enabled | First step of M0 |

**Verified online:** .NET 10 images are Ubuntu-based, 24.04 by default ([Microsoft](https://learn.microsoft.com/en-us/dotnet/core/compatibility/containers/10.0/default-images-use-ubuntu)). On GitHub Free, protected branches and rulesets work only on **public** repositories ([GitHub](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches)). ARM64 runners are free for public repositories and use your plan's minutes on private ones ([GitHub](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)). `Guid.ToByteArray(bool bigEndian)` exists ([Microsoft](https://learn.microsoft.com/en-us/dotnet/api/system.guid.tobytearray?view=net-10.0)).

---

## 2. Learning objectives and prerequisites

### Before M1

| Topic | Who | You are ready when you can answer |
|---|---|---|
| Git branches, rebase, pull requests | both | Why rebase your own branch but never a shared one? |
| Images, containers, volumes | both | What survives when a container is removed? |
| Directed multigraphs, BFS | both | Why can two accounts have many edges? |
| SQL transactions and constraints | both | What does a unique index stop that application code cannot? |
| Alignment, padding, endianness | A | Why is `{uint32; uint64}` 16 bytes, not 12? |
| Ownership across a C boundary | A | Who frees memory allocated inside the library? |
| Ethereum logs and topics | A | Where are sender, recipient and value in a `Transfer` log? |
| Isolation levels and row locks | B | What does a second `UPDATE` of a locked row do under `READ COMMITTED`? |
| Idempotency and HTTP status codes | B | Why can a client safely retry only with a key? |
| STRIDE threat modelling | B | Name one threat per trust boundary |

### By the end of Phase 0

- **A** can design a stable binary interface, explain every byte of `tg_edge`, and define time-respecting order precisely.
- **B** can express money and history invariants as constraints, write them as failing tests, and model threats and state machines.
- **Both** can explain any contract from memory, trace one transfer from API request to engine edge, and say why each decision was made.

---

## 3. Major decisions

Architecture decisions 001-018 are settled in the spec. These are the Phase 0 ones.

### Phase 0 decisions

### D1. Contract-first
**What:** write schemas, header and DDL before implementation. **Why:** two people build against each other from day one. **How:** each contract is a file plus a check that runs in CI. **Alternatives:** code-first (faster start, contracts drift); documents only (nothing enforces them). **Trade-off:** two weeks with no running product, and some contracts will be revised in P1-P2.

### D2. Dev container on Ubuntu 24.04
**What:** `.devcontainer/` built from the .NET 10 SDK `noble` image plus compilers. **Why:** identical toolchains, and native binaries that run in the runtime image. A library built in your WSL (26.04, newer glibc) may fail to load there. **How:** VS Code reopens the folder inside the container. **Alternatives:** native WSL installs (faster, machines drift); Nix (exact, steep). **Trade-off:** needs Docker running and a few GB of memory.

### D3. One repository, in the WSL filesystem
**What:** `~/dev/trust-graph` inside Ubuntu. **Why:** contracts and both sides change in one reviewed commit; Linux builds are much faster on ext4 than on `/mnt/c`; OneDrive must not sync a Git directory. **How:** open it with VS Code's WSL and Dev Containers support. **Alternatives:** `C:\dev\trust-graph` (easier from Windows, slower builds); several repositories (independent releases, painful contract changes). **Trade-off:** files are reached through `\\wsl$`, and WSL's disk needs backing up by pushing often.

### D4. Public repository (recommended)
**What:** a public GitHub repository. **Why:** branch protection, ARM64 runners and CodeQL are then free, and the work is visible in a portfolio. **How:** synthetic data only, secret scanning from the first commit. **Alternative:** private, with a paid plan for branch protection, metered runner minutes and paid code scanning. **Trade-off:** mistakes are public and a leaked secret is public immediately. **This is your call (§8).**

### D5. Trunk-based flow
**What:** protected `main`, branches `a/<topic>` or `b/<topic>` lasting at most two days, one approving review, squash merge, Conventional Commits. **Why:** small reviews are how each of you learns the other's half. **How:** required checks, no force push, `CODEOWNERS`, a PR template asking *what, why, how verified, what the reviewer should understand*. **Alternatives:** Git Flow (release branches you do not need yet); committing to `main` (no review). **Trade-off:** waiting for review; agree a 24-hour response.

### D6. A narrow C ABI
**What:** plain C functions over fixed-width data, not C++ objects. **Why:** .NET cannot safely call C++ classes, and the layout must not depend on the compiler. **How:** opaque handles, explicit sizes, immutable result handles. **Alternatives:** C++/CLI (Windows only); SWIG (generated, hides the lesson); a separate C++ gRPC service (more network, less interop learning). **Trade-off:** hand-written marshalling.

### D7. Fixtures are events plus expected answers
**What:** each fixture is a list of production-shaped events followed by queries with exact results. **Why:** one file tests the schema, the C# reference graph and the engine. **How:** JSON, checked for structure now and executed in P2. **Alternatives:** test cases written separately in C++ and C# (they diverge); only random tests (no agreed truth). **Trade-off:** hand-computing answers is slow, which is the point.

### D8. A reference DDL with invariant tests
**What:** plain SQL plus tests that try to break it. **Why:** a written invariant that was never violated on purpose is a guess. **How:** run against a PostgreSQL 18 container; P2's EF Core migrations must pass the same tests. **Alternatives:** wait for EF migrations (invariants found late); diagrams only. **Trade-off:** the schema exists twice until P2.

### D9. Hand-written OpenAPI and protobuf
**What:** the files are the source; from P1 a test compares ASP.NET's generated document with them. **Why:** clients and reviewers need a stable contract that changes only on purpose. **How:** write the file, lint it, diff it in review. **Alternatives:** code-first OpenAPI (less typing, the API becomes whatever was coded). **Trade-off:** manual upkeep.

### D10. Python for contract checks
**What:** `jsonschema` and `openapi-spec-validator`, tests with stdlib `unittest`; `buf`, `gitleaks` and `actionlint` as binaries. **Why:** short scripts, independent of both product stacks. **Alternatives:** a .NET test project (belongs to P1); Node tools (a third runtime). **Trade-off:** one more language to read.

### Design decisions from the spec that Phase 0 turns into contracts

These explain existing ADRs (no new numbers).

| Decision | What and how | Why | Alternatives | Trade-off |
|---|---|---|---|---|
| X1. Visibility intervals and watermark vectors (004, 007) | each edge carries `[from, to)` per stream; a view names one version per stream | reorgs and reversals change history, and a result must be reproducible | update rows in place; copy a snapshot per version | more memory and a version check on every edge |
| X2. Temporal order key (007) | time, then chain position, then transfer ID; "may follow" is stricter than sorting | one block shares one timestamp, and money cannot move before it arrives | timestamps only; arrival order at our indexer | equal off-chain times never form a path, so some real paths are missed |
| X3. 256-bit storage, 128-bit engine (008) | exact value in PostgreSQL; two `uint64` in the engine, else a flag | ERC-20 values are `uint256`, but almost all fit 128 bits | 64-bit (loses data); 256-bit arithmetic in the engine | amount rules cannot judge oversized edges |
| X4. Chain identity (spec §5, §11) | UUIDv5 from chain, address or block hash and log index | re-indexing must produce the same IDs, and a reorg must produce new ones | random IDs (duplicates on replay); transaction hash (several logs share it) | the name format can never change |
| X5. Gapless versions from a locked row (003) | `UPDATE stream_heads ... RETURNING` inside the write transaction | a reader can trust that nothing below version N is still coming | sequences (leave gaps, commit out of order); logical decoding | writers to one stream queue behind each other |
| X6. Strict event versioning (018) | readers reject unknown fields and versions; readers ship before writers | a silently ignored field would make two instances build different graphs | tolerant readers; rewriting old events | every payload change takes two releases |

---

## 4. Files created in Phase 0

```
TrustGraph/
  .devcontainer/{devcontainer.json, Dockerfile}
  .github/{workflows/ci.yml, CODEOWNERS, pull_request_template.md}
  .editorconfig  .gitattributes  .gitignore  .gitleaks.toml  .clang-format  README.md  CLAUDE.md
  docs/architecture/{trust-graph-v1.2.md, graph-semantics.md, data-representation.md, processing.md}
  docs/adr/0001..0028-*.md
  docs/phases/{phase-0-plan.md, phase-0-notes.md}
  docs/threat-model/threat-model.md
  engine/include/trustgraph/tg.h
  engine/tests/abi_check/{check.c, check.cpp}
  contracts/abi/abi.md
  contracts/events/*.schema.json
  contracts/openapi/trustgraph.v1.yaml
  contracts/proto/{buf.yaml, trustgraph/v1/graph_query.proto}
  contracts/sql/{001_core.sql, invariants_test.sql, concurrency_test.sh}
  contracts/fixtures/{graph/, invalid/, debug/}
  contracts/vectors/{ids.json, amounts.json, hashes.json}
  tools/contracts/{check_fixtures.py, check_openapi.py, requirements.txt, tests/}
  tools/dev/check-env.sh
  deploy/compose/contracts-test.yml
```

No empty placeholder folders.

---

## 5. Milestones

| # | Milestone | A h | B h | Depends on |
|---|---|---|---|---|
| M0 | Environment and repository | 4 | 4 | approval |
| M1 | Decision records | 3 | 2 | M0 |
| M2 | Graph semantics and chain representation | 6 | 2 | M1 |
| M3 | Shared fixtures | 5 | 3 | M2 |
| M4 | C ABI contract | 7 | 1 | M3 |
| M5 | Domain model and database | 1 | 7 | M3 |
| M6 | Events, REST and gRPC | 1 | 6 | M5 |
| M7 | Processing states and threat model | 1 | 3 | M6 |
| M8 | CI complete, proof and sign-off | 2 | 2 | M4, M7 |
| | **Total** | **30** | **30** | |

M4 and M5 run in parallel. Every milestone ends with a **review gate**: the other developer reviews the PR, adds or changes something, and each answers the gate questions aloud.

---

### M0: Environment and repository

**Files:** `.devcontainer/*`, `.gitattributes`, `.editorconfig`, `.gitignore`, `README.md`, `.github/{CODEOWNERS,pull_request_template.md,workflows/ci.yml}`, `tools/dev/check-env.sh`, `docs/architecture/trust-graph-v1.2.md`, `docs/phases/phase-0-plan.md`.

**Produces:** a repository both can clone; `tools/dev/check-env.sh` exits 0 inside the container.

- [ ] **both:** start Docker Desktop, enable WSL integration for Ubuntu, confirm `docker run --rm hello-world` inside WSL.
- [ ] **A:** create the repository under your account and invite B; copy in the spec and this plan; first commit.
- [ ] **A:** write `check-env.sh`. It prints each version and fails below a floor (GCC 13, CMake 3.28, .NET SDK 10.0, Python 3.11; `clang`, `ninja`, `buf` present). Docker is checked separately on the host, with `docker compose version`.
- [ ] **A:** run it on the bare WSL. Expected: **FAIL**, naming CMake, Ninja, Clang, .NET and Buf.
- [ ] **A:** write the dev container, with the Python tools in a virtual environment (Ubuntu 24.04 blocks system-wide `pip`); run the script inside. Expected: PASS. The container gets no Docker socket: Compose runs from the WSL shell, so mounted paths resolve correctly.
- [ ] **B:** add `.gitattributes` (`* text=auto eol=lf`), PR template and `CODEOWNERS`.
- [ ] **A:** set branch protection (only the repository owner can, on a personal account).
- [ ] **B:** add `ci.yml` with `secrets` (gitleaks) and `workflows` (actionlint) jobs.
- [ ] **B:** add `.gitleaks.toml` with a canary rule `TG-CANARY-[a-z0-9]{16}`, which no real provider uses, then push a PR containing a canary. Expected: `secrets` **fails**. Close it unmerged.
- [ ] **both:** commit `chore: repository, dev container and CI shell`.

**Gate:** What is the difference between an image and a dev container? Why does a red check block the merge?

### M1: Decision records

**Files:** `docs/adr/0001..0028-*.md`, one page each: context, decision, alternatives, consequences, status.

- [ ] **A:** ADRs 001, 006-009, 013-016 from the spec. **B:** 002-005, 010-012, 017-018.
- [ ] **both:** D1-D10 above become ADRs 019-028. The clarifications in §7 are folded into the ADR they refine.
- [ ] **both:** each reviews the other's ADRs and writes one "what would make us reverse this" line per record.

**Gate:** pick three ADRs at random; the non-author argues for the rejected alternative, the author answers.

### M2: Graph semantics and chain representation

**Files:** `docs/architecture/graph-semantics.md` (A), `docs/architecture/data-representation.md` (A writes, B reviews), `contracts/vectors/{ids,amounts,hashes}.json`.

**Graph rules to write down:**

| Rule | Definition |
|---|---|
| Edge order | `(occurred_at, chain_id, block_number, transaction_index, log_index, transfer_id)`; chain fields are 0 off-chain |
| May follow | same non-zero `chain_id`: strictly later `(block, tx, log)`; otherwise strictly later `occurred_at` |
| Visible | some interval has `from <= W[stream] < to` (half-open) |
| Reversed in view | the reversal edge is visible in that view |
| Zero value | `lo = hi = 0` **and** `AMOUNT_OUT_OF_RANGE` not set; an oversized amount is never zero |
| Default filter | excludes zero-value and reversed edges; flags include them |
| Self-loops | appear in neighbourhoods and exports; ignored by paths, cycles, components |
| Neighbourhood | level by level; contains every filtered edge traversed from a node with depth < k; nodes ordered by `(depth, id)`, edges by edge order |
| Hubs | reached but not expanded, unless a seed or `EXPAND_HUBS` |
| Shortest path | fewest hops, then earliest arrival (the order tuple without the ID), then smallest ID sequence |
| Label dominance | with no more hops: same chain, earlier order key dominates; across chains, strictly earlier time dominates; otherwise keep both |
| Cycle | time-respecting, 2 to 6 edges, one asset, no repeated account, `last - first <= window` (inclusive); reported from its earliest edge |
| Amount tolerance | each consecutive pair: `abs(next - prev) * 10000 <= bps * prev`, widened arithmetic; out-of-range amounts never match |
| Components | on the filtered view, over accounts with a visible edge; numbered by smallest member ID |
| Truncation | work is done in a fixed order, so a cut result is the same every run |

**Hashed bytes:** canonical JSON per [RFC 8785](https://www.rfc-editor.org/rfc/rfc8785) (sorted keys, no whitespace, UTF-8), with UUIDs lowercase, amounts as strings and times as `YYYY-MM-DDTHH:MM:SS.ffffffZ`. `content_hash` is SHA-256 of `{sourceSystem, externalId, sourceAccountId, destinationAccountId, assetId, amountBaseUnits, occurredAt, reversesTransferId}`; `request_hash` is SHA-256 of `{method, path, body}` with the body normalised the same way. A writes one vector for each in `hashes.json`; B recomputes them independently.

**Chain representation to write down:**

| Field | Stored | Text form |
|---|---|---|
| Address | 20 bytes | `0x` + 40 lowercase hex; checksum case for display only |
| Block and transaction hash | 32 bytes | `0x` + 64 lowercase hex |
| Block number | `bigint` | decimal string |
| Transaction and log index | `int` | number |
| Value | `uint256` → `NUMERIC(78,0)` | decimal string |
| Time | block header seconds → microseconds | RFC 3339 |
| `source_system` / `external_id` | `eip155:1` / `<blockHash>:<logIndex>` | |
| Account ID | UUIDv5 of `eip155:<chainId>:<address>` | |
| Transfer ID | UUIDv5 of `eip155:<chainId>:<blockHash>:<logIndex>` | |

The UUIDv5 namespace is `211fffd3-6226-51f1-b4ad-ef368a9fcfb9` (UUIDv5 of `urn:trustgraph:chain:v1` in the URL namespace). `ids.json` pins:

| Name | UUID |
|---|---|
| `eip155:1:0x1111111111111111111111111111111111111111` | `bd42561e-b1fa-562c-bebc-2bc0d3741ebb` |
| `eip155:1:0xabababababababababababababababababababababababababababababababab:203` | `ffc6079c-5db1-56d8-ba0f-246077dc2dfb` |

- [ ] **A:** write both documents. **B:** check each rule against one example and raise every ambiguity as a PR comment.
- [ ] **A:** write `ids.json` and `amounts.json` (0, 1, 2^128-1, 2^128, 2^128+5, 2^256-1, with expected `lo`, `hi`, flag).
- [ ] Commit `docs: graph semantics and data representation`.

**Gate:** Can A→B→C be a path if both transfers have the same timestamp? Why is a transaction hash not enough to identify a transfer?

### M3: Shared fixtures

**Files:** `contracts/fixtures/**`, `tools/contracts/check_fixtures.py`, `tools/contracts/tests/test_check_fixtures.py`, event schemas for `TransferRecorded`, `TransferReversed`, `ChainSegmentApplied`.

**Produces:** `check_fixtures.py <dir>` exits 0 or lists `file: CODE: detail`. Format: `{ "name", "events": [...], "queries": [ {"op", "view", ..., "expect"} ] }`.

Times below are on 2027-01-01 UTC. "A→B 100 10:00" is amount and time.

| Fixture | Events | Expected |
|---|---|---|
| F01 neighbourhood | e1 A→B 100 10:00; e2 B→C 100 10:01; e3 C→D 100 10:02; e4 E→A 50 10:03 | from A, 2 hops, out: A0 B1 C2, edges e1 e2. Both directions: A0 B1 E1 C2, edges e1 e2 e4 |
| F02 same block | one block, chain 1: e1 A→B (tx 0, log 5); e2 B→C (tx 1, log 9); e3 B→D (tx 0, log 2) | temporal A→C = e1 e2; temporal A→D none; static A→D = e1 e3 |
| F03 equal time | off-chain A→B and B→C both 10:00 | temporal A→C none; static = both edges |
| F04 cycle | e1 A→B 1000 10:00; e2 B→C 990 11:00; e3 C→A 980 12:00 | window 2h, 500 bps: one cycle e1 e2 e3. Window 2h minus 1 µs: none. 102 bps: found. 101 bps: none |
| F05 false cycle | A→B 10:00; B→C 09:00; C→A 11:00 | temporal cycles none; strong component {A,B,C} |
| F06 reversal | v1: t1 A→B 500 10:00; v2: r1 B→A 500 10:05 reverses t1 | view 1: path A→B = t1. View 2: no path, no cycle; with `INCLUDE_REVERSED` the neighbourhood shows t1 r1 |
| F07 reorg and back | chain v1 adds c1 A→B; v2 retracts c1, adds c2 A→C; v3 retracts c2, adds c1 | view 1 {c1}; view 2 {c2}; view 3 {c1}; query 4, a view omitting `chain:1`: `INVALID_ARGUMENT` |
| F08 zero and self | chain: z A→B 0 10:00; s A→A 10 10:01; n B→C 5 10:02 | default from A, out, 2 hops: nodes A, edges s. With `INCLUDE_ZERO`: A B C, edges z s n |
| F09 large amounts | chain: A→B 2^128-1 10:00; A→C 2^128 10:01; A→D 2^128+5 10:02; A→E 2^256-1 10:03 | default neighbourhood from A returns **all four** edges; first exact; others `lo=hi=0` with `AMOUNT_OUT_OF_RANGE` |

**Invalid fixtures, each with its error code:** `AMOUNT_FORMAT` (`""`, `"00"`, `"01"`, `"-1"`, `"+1"`, `"1.0"`, `"1e3"`, `" 1"`, JSON number), `AMOUNT_RANGE` (2^256), `LEDGER_AMOUNT_ZERO`, `LEDGER_SELF_TRANSFER`, `VERSION_GAP`, `UNKNOWN_TYPE`, `UNKNOWN_SCHEMA_VERSION`, `TIME_PRECISION` (7 fraction digits), `RETRACT_NOT_OPEN`, `DOUBLE_OPEN`, `BLOCK_TIME_ORDER` (later block, earlier time), `UNKNOWN_ID` in an expectation.

- [ ] **B:** write `test_every_invalid_fixture_reports_its_code`: for each file in `invalid/`, assert exit status 1 and the code named by the file.
- [ ] Run `python -m unittest discover -s tools/contracts/tests`. Expected: FAIL, no checker.
- [ ] **B:** write the checker (schema validation, then the semantic checks above). Expected: PASS.
- [ ] **A:** write F01-F09; **B:** recompute every expected answer by hand with the `expect` blocks hidden, and resolve differences.
- [ ] Run `python tools/contracts/check_fixtures.py contracts/fixtures/graph`. Expected: `9 fixtures, 0 errors`. Add the `contracts` CI job. Commit.

**Gate:** B explains F02 and F04 to A; A explains why F06 needs a view.

### M4: C ABI contract (A)

**Files:** `engine/include/trustgraph/tg.h`, `engine/tests/abi_check/{check.c,check.cpp}`, `contracts/abi/abi.md`.

**Produces:** the interface P1 implements and .NET mirrors.

```c
#ifndef TRUSTGRAPH_TG_H
#define TRUSTGRAPH_TG_H
#include <stddef.h>
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#define TG_CHECK(cond, text) static_assert(cond, text)
#else
#define TG_CHECK(cond, text) _Static_assert(cond, text)
#endif
#define TG_ASSERT_SIZE(t, n) TG_CHECK(sizeof(t) == (n), #t " size")

#if defined(_WIN32)
#define TG_CALL __cdecl
#ifdef TG_BUILD
#define TG_API __declspec(dllexport)
#else
#define TG_API __declspec(dllimport)
#endif
#else
#define TG_CALL
#define TG_API __attribute__((visibility("default")))
#endif

#define TG_ABI_MAJOR 1u
#define TG_ABI_MINOR 0u

typedef int32_t tg_status;
enum { TG_OK = 0, TG_INVALID_ARGUMENT, TG_VERSION_MISMATCH, TG_VIEW_NOT_APPLIED, TG_OUT_OF_MEMORY,
       TG_LIMIT_EXCEEDED, TG_CANCELLED, TG_BUFFER_TOO_SMALL, TG_POISONED, TG_INTERNAL };

#define TG_OPEN UINT64_MAX
enum { TG_EDGE_AMOUNT_OUT_OF_RANGE = 1, TG_EDGE_IS_REVERSAL = 2, TG_EDGE_REVERSED_IN_VIEW = 4 };
enum { TG_FILTER_INCLUDE_ZERO = 1, TG_FILTER_INCLUDE_REVERSED = 2, TG_FILTER_BY_ASSET = 4, TG_FILTER_EXPAND_HUBS = 8 };
enum { TG_DIR_OUT = 1, TG_DIR_IN = 2, TG_DIR_BOTH = 3 };
enum { TG_PATH_STATIC = 1, TG_PATH_TEMPORAL = 2 };
enum { TG_COMPONENTS_WEAK = 1, TG_COMPONENTS_STRONG = 2 };
enum { TG_HIT_NODES = 1, TG_HIT_EDGES = 2, TG_HIT_PATHS = 4, TG_HIT_WORK = 8, TG_HIT_TIMEOUT = 16 };

typedef struct tg_id { uint8_t bytes[16]; } tg_id;               /* RFC 9562 byte order */
typedef struct tg_amount { uint64_t lo, hi; } tg_amount;

typedef struct tg_error { uint32_t struct_size, struct_version; int32_t code; uint32_t reserved0; char message[240]; } tg_error;

/* Array elements: no struct_size; layout is checked once through tg_layout_info. */
typedef struct tg_edge {
  tg_id transfer_id, source_id, destination_id, asset_id;
  tg_amount amount;
  int64_t occurred_at_us;
  uint64_t block_number;
  uint32_t transaction_index, log_index;
  uint64_t chain_id;
  uint32_t flags, reserved0;
} tg_edge;
typedef struct tg_reversal { tg_id original_id, reversal_id; } tg_reversal;
typedef struct tg_interval { tg_id transfer_id; uint32_t stream_code, reserved0; uint64_t from_version, to_version; } tg_interval;
typedef struct tg_watermark { uint32_t stream_code, reserved0; uint64_t version; } tg_watermark;
typedef struct tg_node { tg_id account_id; uint32_t depth, component, flags, reserved0; } tg_node;
typedef struct tg_path { uint64_t first_step; uint32_t length, reserved0; } tg_path;

/* Parameter structs: the caller sets struct_size and struct_version. */
typedef struct tg_graph_options { uint32_t struct_size, struct_version; uint64_t max_edges, max_accounts, memory_budget_bytes; } tg_graph_options;
typedef struct tg_batch {
  uint32_t struct_size, struct_version, stream_code, reserved0;
  uint64_t stream_version;
  const tg_edge* edges;         uint64_t edge_count;
  const tg_id* retracted;       uint64_t retracted_count;
  const tg_reversal* reversals; uint64_t reversal_count;
} tg_batch;
typedef struct tg_load {
  uint32_t struct_size, struct_version;
  const tg_edge* edges;         uint64_t edge_count;
  const tg_interval* intervals; uint64_t interval_count;
  const tg_reversal* reversals; uint64_t reversal_count;
  const tg_watermark* marks;    uint64_t mark_count;
} tg_load;
typedef struct tg_view { uint32_t struct_size, struct_version; const tg_watermark* marks; uint64_t mark_count; } tg_view;
typedef struct tg_limits { uint32_t struct_size, struct_version, max_hops, max_nodes, max_edges, max_paths; uint64_t work_budget; int64_t timeout_us; } tg_limits;
typedef struct tg_filter {
  uint32_t struct_size, struct_version;
  tg_id asset_id;
  int64_t from_us, to_us;       /* from inclusive, to exclusive */
  uint32_t flags, direction;
  const tg_id* hubs; uint64_t hub_count;
} tg_filter;
typedef struct tg_cycle_params { uint32_t struct_size, struct_version, max_length, tolerance_bps; int64_t window_us; } tg_cycle_params;
typedef struct tg_summary {
  uint32_t struct_size, struct_version;
  uint64_t node_count, edge_count, path_count, path_step_count, interval_count, reversal_count;
  uint32_t truncated, limits_hit;
} tg_summary;
typedef struct tg_stats { uint32_t struct_size, struct_version; uint64_t edge_count, account_count, interval_count, memory_bytes; uint32_t poisoned, reserved0; } tg_stats;

TG_ASSERT_SIZE(tg_id, 16);          TG_ASSERT_SIZE(tg_amount, 16);        TG_ASSERT_SIZE(tg_error, 256);
TG_ASSERT_SIZE(tg_edge, 120);       TG_ASSERT_SIZE(tg_reversal, 32);      TG_ASSERT_SIZE(tg_interval, 40);
TG_ASSERT_SIZE(tg_watermark, 16);   TG_ASSERT_SIZE(tg_node, 32);          TG_ASSERT_SIZE(tg_path, 16);
TG_ASSERT_SIZE(tg_graph_options, 32); TG_ASSERT_SIZE(tg_batch, 72);       TG_ASSERT_SIZE(tg_load, 72);
TG_ASSERT_SIZE(tg_view, 24);        TG_ASSERT_SIZE(tg_limits, 40);        TG_ASSERT_SIZE(tg_filter, 64);
TG_ASSERT_SIZE(tg_cycle_params, 24); TG_ASSERT_SIZE(tg_summary, 64);      TG_ASSERT_SIZE(tg_stats, 48);

#define TG_AT(t, m, n) TG_CHECK(offsetof(t, m) == (n), #t "." #m " offset")
TG_AT(tg_amount, lo, 0); TG_AT(tg_amount, hi, 8);
TG_AT(tg_error, struct_size, 0); TG_AT(tg_error, struct_version, 4); TG_AT(tg_error, code, 8);
TG_AT(tg_error, reserved0, 12); TG_AT(tg_error, message, 16);
TG_AT(tg_edge, transfer_id, 0); TG_AT(tg_edge, source_id, 16); TG_AT(tg_edge, destination_id, 32);
TG_AT(tg_edge, asset_id, 48); TG_AT(tg_edge, amount, 64); TG_AT(tg_edge, occurred_at_us, 80);
TG_AT(tg_edge, block_number, 88); TG_AT(tg_edge, transaction_index, 96); TG_AT(tg_edge, log_index, 100);
TG_AT(tg_edge, chain_id, 104); TG_AT(tg_edge, flags, 112); TG_AT(tg_edge, reserved0, 116);
TG_AT(tg_reversal, original_id, 0); TG_AT(tg_reversal, reversal_id, 16);
TG_AT(tg_interval, transfer_id, 0); TG_AT(tg_interval, stream_code, 16); TG_AT(tg_interval, reserved0, 20);
TG_AT(tg_interval, from_version, 24); TG_AT(tg_interval, to_version, 32);
TG_AT(tg_watermark, stream_code, 0); TG_AT(tg_watermark, reserved0, 4); TG_AT(tg_watermark, version, 8);
TG_AT(tg_node, account_id, 0); TG_AT(tg_node, depth, 16); TG_AT(tg_node, component, 20); TG_AT(tg_node, flags, 24);
TG_AT(tg_node, reserved0, 28);
TG_AT(tg_path, first_step, 0); TG_AT(tg_path, length, 8); TG_AT(tg_path, reserved0, 12);
TG_AT(tg_graph_options, struct_size, 0); TG_AT(tg_graph_options, struct_version, 4);
TG_AT(tg_graph_options, max_edges, 8); TG_AT(tg_graph_options, max_accounts, 16);
TG_AT(tg_graph_options, memory_budget_bytes, 24);
TG_AT(tg_batch, struct_size, 0); TG_AT(tg_batch, struct_version, 4); TG_AT(tg_batch, stream_code, 8);
TG_AT(tg_batch, reserved0, 12); TG_AT(tg_batch, stream_version, 16); TG_AT(tg_batch, edges, 24);
TG_AT(tg_batch, edge_count, 32); TG_AT(tg_batch, retracted, 40); TG_AT(tg_batch, retracted_count, 48);
TG_AT(tg_batch, reversals, 56); TG_AT(tg_batch, reversal_count, 64);
TG_AT(tg_load, struct_size, 0); TG_AT(tg_load, struct_version, 4); TG_AT(tg_load, edges, 8);
TG_AT(tg_load, edge_count, 16); TG_AT(tg_load, intervals, 24); TG_AT(tg_load, interval_count, 32);
TG_AT(tg_load, reversals, 40); TG_AT(tg_load, reversal_count, 48); TG_AT(tg_load, marks, 56);
TG_AT(tg_load, mark_count, 64);
TG_AT(tg_view, struct_size, 0); TG_AT(tg_view, struct_version, 4); TG_AT(tg_view, marks, 8);
TG_AT(tg_view, mark_count, 16);
TG_AT(tg_limits, struct_size, 0); TG_AT(tg_limits, struct_version, 4); TG_AT(tg_limits, max_hops, 8);
TG_AT(tg_limits, max_nodes, 12); TG_AT(tg_limits, max_edges, 16); TG_AT(tg_limits, max_paths, 20);
TG_AT(tg_limits, work_budget, 24); TG_AT(tg_limits, timeout_us, 32);
TG_AT(tg_filter, struct_size, 0); TG_AT(tg_filter, struct_version, 4); TG_AT(tg_filter, asset_id, 8);
TG_AT(tg_filter, from_us, 24); TG_AT(tg_filter, to_us, 32); TG_AT(tg_filter, flags, 40);
TG_AT(tg_filter, direction, 44); TG_AT(tg_filter, hubs, 48); TG_AT(tg_filter, hub_count, 56);
TG_AT(tg_cycle_params, struct_size, 0); TG_AT(tg_cycle_params, struct_version, 4);
TG_AT(tg_cycle_params, max_length, 8); TG_AT(tg_cycle_params, tolerance_bps, 12);
TG_AT(tg_cycle_params, window_us, 16);
TG_AT(tg_summary, struct_size, 0); TG_AT(tg_summary, struct_version, 4); TG_AT(tg_summary, node_count, 8);
TG_AT(tg_summary, edge_count, 16); TG_AT(tg_summary, path_count, 24); TG_AT(tg_summary, path_step_count, 32);
TG_AT(tg_summary, interval_count, 40); TG_AT(tg_summary, reversal_count, 48); TG_AT(tg_summary, truncated, 56);
TG_AT(tg_summary, limits_hit, 60);
TG_AT(tg_stats, struct_size, 0); TG_AT(tg_stats, struct_version, 4); TG_AT(tg_stats, edge_count, 8);
TG_AT(tg_stats, account_count, 16); TG_AT(tg_stats, interval_count, 24); TG_AT(tg_stats, memory_bytes, 32);
TG_AT(tg_stats, poisoned, 40); TG_AT(tg_stats, reserved0, 44);

typedef struct tg_graph tg_graph;
typedef struct tg_result tg_result;
typedef struct tg_cancel tg_cancel;

TG_API uint32_t TG_CALL tg_abi_version(void);  /* (major << 16) | minor */
TG_API tg_status TG_CALL tg_layout_info(uint32_t* sizes, uint32_t capacity, uint32_t* count);
TG_API tg_status TG_CALL tg_graph_create(const tg_graph_options* options, tg_graph** out, tg_error* error);
TG_API void TG_CALL tg_graph_destroy(tg_graph* graph);
TG_API tg_status TG_CALL tg_graph_load(tg_graph* graph, const tg_load* load, tg_error* error);  /* empty graph only */
TG_API tg_status TG_CALL tg_graph_apply_batch(tg_graph* graph, const tg_batch* batch, tg_error* error);
TG_API tg_status TG_CALL tg_graph_stats(const tg_graph* graph, tg_stats* stats, tg_error* error);

TG_API tg_status TG_CALL tg_query_neighborhood(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
    const tg_limits* limits, const tg_id* seeds, uint64_t seed_count, const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_paths(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
    const tg_limits* limits, const tg_id* source, const tg_id* target, uint32_t mode, const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_cycles(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
    const tg_limits* limits, const tg_id* account, const tg_cycle_params* params, const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_components(const tg_graph* graph, const tg_view* view, const tg_filter* filter,
    const tg_limits* limits, uint32_t kind, const tg_cancel* cancel, tg_result** out, tg_error* error);
TG_API tg_status TG_CALL tg_query_export(const tg_graph* graph, const tg_view* view, const tg_cancel* cancel, tg_result** out, tg_error* error);

TG_API tg_status TG_CALL tg_result_info(const tg_result* result, tg_summary* summary, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_nodes(const tg_result* result, tg_node* out, uint64_t capacity, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_edges(const tg_result* result, tg_edge* out, uint64_t capacity, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_paths(const tg_result* result, tg_path* out, uint64_t capacity, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_path_steps(const tg_result* result, tg_id* out, uint64_t capacity, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_intervals(const tg_result* result, tg_interval* out, uint64_t capacity, tg_error* error);
TG_API tg_status TG_CALL tg_result_copy_reversals(const tg_result* result, tg_reversal* out, uint64_t capacity, tg_error* error);
TG_API void TG_CALL tg_result_destroy(tg_result* result);

TG_API tg_status TG_CALL tg_cancel_create(tg_cancel** out, tg_error* error);
TG_API void TG_CALL tg_cancel_request(tg_cancel* cancel);
TG_API void TG_CALL tg_cancel_destroy(tg_cancel* cancel);

#ifdef __cplusplus
}
#endif
#endif
```

**Behaviour to write in `abi.md`:**

- `tg_layout_info` returns, for each struct in the order asserted, its size followed by every member offset, so .NET can check both at startup.
- A batch must be the next version of its stream. It is atomic: on any error the graph is unchanged.
- Adding a known transfer ID requires identical bytes and no open interval. Retracting requires an open one. One batch cannot do both to one ID.
- A view names every stream the engine holds (any with a load mark or an applied batch); a missing one is `TG_INVALID_ARGUMENT`, a version not yet applied is `TG_VIEW_NOT_APPLIED`. The `reference` stream never reaches the engine.
- Hitting a limit or timeout returns `TG_OK` with `truncated`; cancel returns `TG_CANCELLED` and no result.
- `max_hops` is 1-6. Stream codes: `ledger` 1, `reference` 2, `chain:1` 3.
- **Graph hash:** only edges and intervals with `from <= W`, and reversals whose reversal edge qualifies. SHA-256 over `"TGGRAPH1"`, marks by stream code, edges by ID, intervals by `(ID, stream, from)`, reversals by original ID, each list preceded by its `uint64` count and the marks by a `uint32` count. `TG_EDGE_REVERSED_IN_VIEW` is cleared; an interval closed after the view is written as open.

- [ ] Write `check.c` and `check.cpp` including the header. Run `gcc -std=c11 -Wall -Wextra -Wpedantic -Werror -Iengine/include -c engine/tests/abi_check/check.c -o /dev/null`. Expected: FAIL, header missing.
- [ ] Write the header. Run with `gcc`, `clang`, `g++ -std=c++20`, `clang++`. Expected: no output.
- [ ] On a scratch branch, remove one padding field, then swap two same-sized fields. Expected: a size assertion fails, then an offset assertion. Revert.
- [ ] Add `id_order` to `ids.json`: three IDs whose order differs between .NET's default bytes and RFC order.
- [ ] Add the `abi` CI job: amd64 and ARM64 × GCC and Clang. Commit.

**Gate:** B explains who owns a `tg_result` and why caller-sized buffers were rejected. A explains each padding field.

### M5: Domain model and database (B)

**Files:** `contracts/sql/{001_core.sql,invariants_test.sql,concurrency_test.sh}`, `deploy/compose/contracts-test.yml`.

```sql
CREATE TABLE entities (id uuid PRIMARY KEY, kind text NOT NULL CHECK (kind IN ('person','organisation')),
  display_name text NOT NULL, created_at timestamptz NOT NULL DEFAULT clock_timestamp());
CREATE TABLE accounts (id uuid PRIMARY KEY, entity_id uuid REFERENCES entities(id),
  source_system text, external_id text, chain_id bigint, address bytea,
  ingested_by text NOT NULL, created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  UNIQUE (source_system, external_id), UNIQUE (chain_id, address),
  CHECK ((chain_id IS NULL AND address IS NULL AND source_system IS NOT NULL AND external_id IS NOT NULL)
      OR (chain_id IS NOT NULL AND address IS NOT NULL AND octet_length(address) = 20
          AND source_system IS NULL AND external_id IS NULL)));
CREATE TABLE import_batches (id uuid PRIMARY KEY, client_id text NOT NULL,
  item_count int NOT NULL CHECK (item_count BETWEEN 1 AND 1000), accepted_count int NOT NULL, rejected_count int NOT NULL,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(), CHECK (accepted_count + rejected_count = item_count));
CREATE TABLE quarantine (id uuid PRIMARY KEY, import_batch_id uuid NOT NULL REFERENCES import_batches(id),
  item_index int NOT NULL, error_code text NOT NULL, raw_item bytea NOT NULL, UNIQUE (import_batch_id, item_index));
CREATE TABLE ingestion_receipts (id uuid PRIMARY KEY, client_id text NOT NULL, event_id uuid NOT NULL,
  import_batch_id uuid REFERENCES import_batches(id), created_at timestamptz NOT NULL DEFAULT clock_timestamp());
CREATE TABLE assets (id uuid PRIMARY KEY, kind text NOT NULL CHECK (kind IN ('fiat','erc20')),
  code text, chain_id bigint, contract_address bytea, decimals smallint NOT NULL CHECK (decimals BETWEEN 0 AND 77),
  CHECK ((kind = 'fiat' AND code IS NOT NULL AND chain_id IS NULL AND contract_address IS NULL)
      OR (kind = 'erc20' AND chain_id IS NOT NULL AND contract_address IS NOT NULL AND octet_length(contract_address) = 20)));
CREATE UNIQUE INDEX assets_fiat_code ON assets (code) WHERE kind = 'fiat';
CREATE UNIQUE INDEX assets_token ON assets (chain_id, contract_address) WHERE kind = 'erc20';

CREATE TABLE transfers (
  id uuid PRIMARY KEY,
  source_account_id uuid NOT NULL REFERENCES accounts(id),
  destination_account_id uuid NOT NULL REFERENCES accounts(id),
  asset_id uuid NOT NULL REFERENCES assets(id),
  amount numeric(78,0) NOT NULL CHECK (amount >= 0 AND amount <=
    115792089237316195423570985008687907853269984665640564039457584007913129639935),
  occurred_at timestamptz NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  source_kind text NOT NULL CHECK (source_kind IN ('ledger','chain')),
  source_system text NOT NULL, external_id text NOT NULL,
  content_hash bytea NOT NULL CHECK (octet_length(content_hash) = 32),
  reverses_transfer_id uuid UNIQUE REFERENCES transfers(id),
  receipt_id uuid REFERENCES ingestion_receipts(id), ingested_by text NOT NULL,
  chain_id bigint, block_number bigint, block_hash bytea, tx_hash bytea, transaction_index int, log_index int,
  UNIQUE (source_system, external_id),
  UNIQUE (chain_id, block_hash, log_index),
  CHECK (source_kind = 'chain' OR (amount > 0 AND source_account_id <> destination_account_id AND receipt_id IS NOT NULL)),
  CHECK (num_nonnulls(chain_id, block_number, block_hash, tx_hash, transaction_index, log_index)
         = CASE source_kind WHEN 'chain' THEN 6 ELSE 0 END),
  CHECK (octet_length(block_hash) = 32 AND octet_length(tx_hash) = 32));

CREATE TABLE relationship_observations (id uuid PRIMARY KEY, kind text NOT NULL, from_id uuid NOT NULL, to_id uuid NOT NULL,
  observed_at timestamptz NOT NULL, valid_from timestamptz NOT NULL, valid_to timestamptz CHECK (valid_to > valid_from),
  state text NOT NULL CHECK (state IN ('observed','verified','disputed')), source_system text NOT NULL, evidence_ref text,
  supersedes_id uuid UNIQUE REFERENCES relationship_observations(id),
  receipt_id uuid NOT NULL REFERENCES ingestion_receipts(id), ingested_by text NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT clock_timestamp());

CREATE TABLE stream_heads (stream_id text PRIMARY KEY CHECK (stream_id IN ('ledger','reference','chain:1')),
  version bigint NOT NULL DEFAULT 0 CHECK (version BETWEEN 0 AND 9007199254740991));
INSERT INTO stream_heads (stream_id) VALUES ('ledger'), ('reference'), ('chain:1');
CREATE TABLE visibility_intervals (subject_id uuid NOT NULL, stream_id text NOT NULL REFERENCES stream_heads,
  from_version bigint NOT NULL CHECK (from_version >= 1), to_version bigint CHECK (to_version > from_version),
  PRIMARY KEY (subject_id, stream_id, from_version));
CREATE UNIQUE INDEX visibility_one_open ON visibility_intervals (subject_id) WHERE to_version IS NULL;
CREATE TABLE domain_events (event_id uuid PRIMARY KEY, stream_id text NOT NULL REFERENCES stream_heads,
  version bigint NOT NULL CHECK (version >= 1), type text NOT NULL, schema_version int NOT NULL,
  recorded_at timestamptz NOT NULL, trace_id text NOT NULL, payload_bytes bytea NOT NULL,
  UNIQUE (stream_id, version));
CREATE TABLE idempotency_keys (client_id text NOT NULL, key text NOT NULL, request_hash bytea NOT NULL,
  response_status int NOT NULL, response_body bytea NOT NULL,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(), PRIMARY KEY (client_id, key));
CREATE TABLE leases (name text PRIMARY KEY, owner_id uuid NOT NULL, fencing_token bigint NOT NULL,
  expires_at timestamptz NOT NULL);
CREATE TABLE projection_checkpoints (projector text NOT NULL, stream_id text NOT NULL REFERENCES stream_heads,
  scheduled_version bigint NOT NULL, PRIMARY KEY (projector, stream_id));
CREATE TABLE evaluation_queue (account_id uuid NOT NULL, window_bucket bigint NOT NULL,
  dirty_gen bigint NOT NULL, done_gen bigint NOT NULL DEFAULT 0,
  required_watermark jsonb NOT NULL, done_watermark jsonb,
  PRIMARY KEY (account_id, window_bucket), CHECK (done_gen <= dirty_gen));

CREATE ROLE tg_api;
GRANT SELECT, INSERT ON entities, accounts, assets, transfers, relationship_observations, import_batches, quarantine,
  ingestion_receipts, visibility_intervals, domain_events, idempotency_keys TO tg_api;
GRANT UPDATE (to_version) ON visibility_intervals TO tg_api;
GRANT SELECT, UPDATE (version) ON stream_heads TO tg_api;
```

Deferred to the phase that builds them: `risk_policies`, `policy_activations`, `hub_entries`, `risk_evaluations`, `alerts`, `alert_evidence`, `cases`, `case_notes`, `case_events`, `audit_events`, `audit_head`, `integrity_leaves`, `checkpoints`, `signing_keys`, `anchors`, `chain_blocks`, `chain_cursors`, `watch_addresses`, `watch_coverage`, `address_flags`, `stream_dispositions`, `compatibility_state`, `sessions`, `data_protection_keys`.

| Test | Assertion |
|---|---|
| I1 | ledger amount 0 → `23514` |
| I2 | chain amount 0 → accepted |
| I3 / I4 | amount 2^256 → `23514`; amount -1 → `23514` |
| I5 | inserting 1.5 stores 2. This documents why validation happens before SQL |
| I6 | duplicate `(source_system, external_id)` → `23505` |
| I7 | second reversal of one transfer → `23505` |
| I8 | second open interval → `23505`; a new one after closing → accepted |
| I9 | `to_version <= from_version` → `23514` |
| I10 | duplicate `(stream_id, version)` → `23505` |
| I11 | as `tg_api`, `UPDATE` or `DELETE` on `domain_events` or `transfers` → `42501` |
| I12 | `done_gen > dirty_gen` → `23514` |
| I13 | duplicate `(client_id, key)` → `23505` |
| I14 | ledger self-transfer → `23514`; chain self-transfer → accepted |
| I15 | chain row missing `log_index` → `23514` |
| I17 | chain account without a 20-byte address → `23514`; duplicate `(chain_id, address)` → `23505` |
| I18 | ledger transfer without a receipt → `23514` |
| I19 | superseding one observation twice → `23505` |
| I16 (shell) | writer 1 takes the next version and rolls back while writer 2 waits: writer 2 gets that same number; no gap |

Rules a row constraint cannot express (a reversal mirrors amount, asset and direction; no reversal of a reversal) are written in `data-representation.md` and tested in P2.

- [ ] Write `invariants_test.sql`: each case in a `DO` block that raises unless the expected error code appears, ending `ALL INVARIANTS PASSED`.
- [ ] From the WSL shell run `docker compose -f deploy/compose/contracts-test.yml run --rm sql-tests`. Expected: FAIL, no tables.
- [ ] Write `001_core.sql`. Expected: `ALL INVARIANTS PASSED`.
- [ ] Write and run `concurrency_test.sh` (I16). Add the `sql` CI job. Commit.

**Gate:** Why is the version taken from a locked row and not a sequence? A explains I8 and I16.

### M6: Events, REST and gRPC (B, A reviews)

**Files:** `contracts/events/*.schema.json`, `contracts/openapi/trustgraph.v1.yaml`, `contracts/proto/**`, `tools/contracts/check_openapi.py`.

**Events.** Envelope: `schemaVersion`, `eventId`, `streamId`, `streamVersion` (integer 1 to 2^53-1), `type`, `recordedAt`, `traceId`, `payload`. Unknown fields are rejected; any payload change raises `schemaVersion`.

| Type | Payload |
|---|---|
| `TransferRecorded` | `transfer` = `transferId`, `sourceAccountId`, `destinationAccountId`, `assetId`, `amountBaseUnits`, `occurredAt`, optional `chain` |
| `TransferReversed` | `transfer`, `reversesTransferId` |
| `TransfersImported` | `batchId`, `transfers` (1-1000) |
| `RelationshipObserved` / `Superseded` | `observationId`, `kind`, `fromId`, `toId`, `observedAt`, `validFrom`, `validTo`, `state` / `observationId`, `supersededById` |
| `ChainSegmentApplied` | `retracted`, `added`, `coverage {added, retracted}`, `cursor {blockNumber, blockHash}` |
| `RiskPolicyActivated` | `activationId`, `policyKey`, `majorVersion`, `minorVersion`, `definitionHash` |
| `HubListChanged` | `added [{hubEntryId, accountId}]`, `retracted` |

`AddressFlagsChanged` is designed in C2.

**REST (OpenAPI 3.1), Phase 0 covers ingestion and graph:**

| Operation | Contract |
|---|---|
| `POST /api/v1/entities`, `/accounts`, `/relationships` | `201` with ID |
| `POST /api/v1/transfers` | requires `Idempotency-Key`; `201` receipt; a replayed key returns the stored status and body; same external ID and content under a new key returns `200` with the existing record; `409` different content |
| `POST /api/v1/transfers/batch` | `202` receipt, at most 1000 items |
| `POST /api/v1/transfers/{id}/reversals` | `201`; `409` already reversed |
| `GET /api/v1/transfers/{id}`, `/receipts/{id}` | `200`, `404` |
| `GET /api/v1/graph/neighborhood`, `/paths`, `/status` | query `minWatermark`; reply `watermark`, `watermarkToken`, `stale`, `truncated`, `coverage`, `limitsApplied`; `503` when unavailable |

All errors are RFC 9457 problem details with `traceId`. `watermarkToken` is base64url of `{"e":<epoch>,"s":{<stream>:<version>}}` with sorted keys; clients treat it as opaque. Alert, case, audit and admin operations are added by P4 and P5.

**gRPC** `trustgraph.v1.GraphQuery`: `GetNeighborhood`, `FindPaths`, `GetStatus`. Requests carry `Watermark minimum {uint32 epoch; repeated StreamPosition positions}` and limits; IDs are 16 `bytes` in RFC order; amounts are `string`. `ReproduceEvaluation` is added in P4, which is a compatible change.

- [ ] **B:** write `test_openapi_is_valid` and a fixture-envelope test. Expected: FAIL.
- [ ] **B:** write the remaining event schemas and the OpenAPI file. Expected: PASS.
- [ ] **B:** write the proto; **A** reviews IDs and limits against `tg.h`. Run `buf lint` and `buf build`. Expected: no output.
- [ ] On a scratch branch commit the proto, then commit a renumbered field and run `buf breaking contracts/proto --against '.git#ref=HEAD~1,subdir=contracts/proto'`. Expected: FAIL. Discard the branch.
- [ ] Add the `proto` CI job, comparing with `.git#branch=main,subdir=contracts/proto` once `main` holds a proto. Commit.

**Gate:** Which changes to an event, a proto field and a REST response are compatible? Why does a replayed key return the original response instead of creating a transfer?

### M7: Processing states and threat model (B, A reviews)

**Files:** `docs/architecture/processing.md`, `docs/threat-model/threat-model.md`.

State diagrams (Mermaid), with every transition naming its trigger and transaction:

- lease: free → held → expired → held by another, token increased;
- queue row: clean → dirty → evaluating → clean, or dirty again if a newer generation arrived;
- alert: open → in review → closed, with "evidence withdrawn" as a marker and never an automatic decision.

Also one sequence diagram: request → transaction → event → apply → schedule → evaluate.

The threat model: data-flow diagram with trust boundaries (browser, `api`, `graph`, `integrity`, `chain`, PostgreSQL, RPC), then per threat: ID, STRIDE class, control, phase, test. Start with:

| ID | Threat | Phase that tests it |
|---|---|---|
| T1 | stolen session or cross-site request | P1 |
| T2 | machine client reuses or floods ingestion | P2 |
| T3 | investigator changes another's case | P5 |
| T4 | crafted input crashes or corrupts the engine | P2 |
| T5 | one query exhausts memory or CPU | P2 |
| T6 | stale worker writes after losing its lease | P3 |
| T7 | audit rows edited or truncated by a database user | P5 |
| T8 | signing key leaked | P5 |
| T9 | RPC provider lies or omits logs | C1 |
| T10 | token name injects script or spreadsheet formula | P6 |
| T11 | secret committed to a public repository | P0 |
| T12 | malicious dependency or action | P0 |

- [ ] **B:** write both documents. **A:** add at least two threats about native code and chain data.
- [ ] Commit `docs: processing states and threat model`.

**Gate:** walk through a crash between evaluating and committing. Which threat has the weakest control today?

### M8: CI complete, proof and sign-off

**Files:** `.github/workflows/ci.yml`, `CLAUDE.md`, `README.md`, `docs/phases/phase-0-notes.md`.

CI jobs: `secrets`, `workflows`, `contracts`, `abi` (4 combinations), `proto`, `sql`. All are required checks.

- [ ] **A:** make all jobs required. **B:** confirm a deliberately broken fixture blocks a merge.
- [ ] **both:** on each machine, clone fresh, open the container, run `check-env.sh` and every check above (the SQL tests from the host shell). Expected: all pass.
- [ ] **both, debug exercise:** each copies a different fixture into `contracts/fixtures/debug/` and plants three mistakes the checker cannot see (a wrong edge, depth or cycle). Swap, find them by hand and record how.
- [ ] **both:** write `phase-0-notes.md`: what was learned, what changed, open questions, actual hours.
- [ ] **both:** each explains the other's contracts and one failure without notes; both sign the ADRs.
- [ ] Commit `docs: phase 0 sign-off` and tag `phase-0`.

**Stop.** Phase 1 gets its own plan and approval.

---

## 6. Ownership, integration points and acceptance

| Engineer A | Engineer B |
|---|---|
| `check-env.sh`, dev container | repository, branch rules, CI |
| graph semantics, data representation, vectors | fixture checker, hand re-derivation of answers |
| fixtures F01-F09 | invalid fixtures |
| `tg.h`, `abi.md` | database DDL and invariant tests |
| review of schemas, proto, threats | events, OpenAPI, proto, state diagrams, threat model |

| Integration point | Must agree on | Checked by |
|---|---|---|
| M3: fixtures ↔ checker | event envelope and expectation format | `contracts` job |
| M4 ↔ M5 | ID byte order, amount range, chain columns ↔ `tg_edge` | `ids.json`, `amounts.json` |
| M4 ↔ M6 | limits, directions, watermarks in proto ↔ `tg_view` | A's review of the proto |
| M5 ↔ M6 | every field of the transfer and relationship events has a column, every `409` a constraint | M6 review checklist |

**Phase 0 is accepted when:**

- [ ] All CI jobs pass on `main`, on amd64 and ARM64.
- [ ] A clean clone passes every check on both machines.
- [ ] Each check has been seen to fail once, on purpose.
- [ ] ADRs signed by both; threat model reviewed.
- [ ] No open ambiguity in graph semantics or data representation.
- [ ] Both pass the shared-understanding check; actual hours recorded.

---

## 7. Clarifications to the frozen baseline (need your approval)

Writing exact contracts exposed points v1.2 left open or worded too loosely. Approving this plan approves these; each is recorded in its ADR.

| # | Clarification |
|---|---|
| C1 | "Ties by external ID" means the transfer's 16-byte ID, not the source's text identifier |
| C2 | Only parameter structs start with `struct_size`; array elements are checked through `tg_layout_info` |
| C3 | ABI 1.0 holds transfers only. Hub lists are query inputs; flag, relationship and feature support arrive as minor versions |
| C4 | Added `tg_graph_load`: batches alone cannot restore historical intervals at startup |
| C5 | Intervals are half-open, and a view must name every stream the engine holds |
| C6 | Every query excludes zero-value and reversed edges unless asked |
| C7 | The ledger rejects self-transfers; chain data keeps them |
| C8 | Timestamps finer than a microsecond are rejected; stream versions stop at 2^53-1 |
| C9 | Any event payload change raises `schemaVersion` |
| C10 | Write order: insert records, lock the stream head, assign the version, then insert intervals and the event. Spec §6 listed intervals before the lock, which cannot work because `from_version` is not yet known |

## 8. Decisions taken

| Question | Decision |
|---|---|
| Visibility and licence | public, Apache-2.0; licence replaced by [ADR 0036](../adr/0036-proprietary-licence.md) |
| Repository and location | `reyansh7/TrustGraph`, at `~/dev/TrustGraph` in WSL (this replaces `trust-graph` in the paths below and above) |
| Who writes | Claude implements; the developers review, test and study |
| Dependencies | approved: `jsonschema`, `openapi-spec-validator`, `buf`, `gitleaks`, `actionlint`, and container images for the .NET 10 SDK, PostgreSQL 18 and Python |
| Still open | the second developer's GitHub username, operating system and CPU type |

## 9. Not verified

The SQL has not run against PostgreSQL. The fixtures' answers are worked by hand and are not executed until P2. Package versions inside the dev container are confirmed when it is first built. The student-pack and private-repository code-scanning terms were not checked. Hours are estimates.
