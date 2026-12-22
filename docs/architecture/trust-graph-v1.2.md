# Trust Graph: architecture and execution plan v1.2

22 December 2026. Proposed baseline, not yet implemented. Replaces the v0.1 blueprint and v1.1.

## 0. Context

Trust Graph ingests financial and Ethereum transfers, builds a temporal relationship graph in a C++ engine, produces evidence-backed risk indicators and supports human investigation.

**Primary objective:** the most practical engineering knowledge, in a platform that is technically credible and ready to run in production. Depth is preferred over speed. Nothing is added only to tick a technology.

Trust Graph is **platform-neutral**: it runs on any container host from its own images and Compose file. Deploying it on Forge is handled separately and is outside this plan.

### Decisions in force

| Topic | Decision |
|---|---|
| Scope | Complete scope kept: C++, algorithms, .NET, fintech, blockchain, Solidity, cryptography, distributed systems, databases, security, performance, observability, future ML |
| Data | Off-chain data synthetic. Public Ethereum mainnet read-only, with no attribution of addresses to people |
| Ownership | **A (you): C++ engine and blockchain.** **B (teammate): .NET backend and application infrastructure** |
| Method | One phase at a time, each explained and verified before the next |

**Evidence labels** used below: **[V]** verified at an authoritative source (§23), **[A]** assumption, **[H]** hypothesis that a named phase must test.

---

## 1. Faults found in v1.1 and their corrections

| # | Fault in v1.1 | Correction |
|---|---|---|
| 1 | Startup loaded tables at the head, so events between the last scheduled version and the head never triggered evaluation: **lost alerts** | Separate in-memory `applied` and durable `scheduled` cursors; scheduling always resumes from the log (§7) |
| 2 | One `(stream, version)` per pending subject cannot track several streams; deleting the row reset the counter | Permanent queue row with `dirty_gen`/`done_gen` and a required watermark **vector** |
| 3 | A new lease holder could evaluate a graph older than what had been scheduled | It evaluates only once `applied` covers `scheduled` |
| 4 | Lease checks used an unspecified clock; a paused holder could block takeover | `clock_timestamp()`, lock-first protocol, transaction timeouts |
| 5 | One added/removed pair cannot express orphaned then canonical again | Visibility **intervals**, at most one open |
| 6 | A reversal drawn as B→A looks like a round trip | Link the pair and exclude both from flow rules from that version |
| 7 | Incremental components break under deletion and time filters | Compute on the filtered view; cache by watermark |
| 8 | A visited set or bidirectional search is wrong for time-respecting paths | Earliest-arrival Pareto labels |
| 9 | Wall-clock deadlines made risk results differ between runs | Evaluation uses deterministic work budgets |
| 10 | Old images "stop on new schema", yet rollback was expected to work | Readers ship before writers; a minimum reader version guards rollback |
| 11 | A skipped poison event made replay and bootstrap disagree | Durable disposition that both honour |
| 12 | Caller-sized buffers ran expensive queries twice, possibly on different versions; thread-local error text | Immutable result handles; per-call error struct |
| 13 | `NUMERIC(78,0)` silently rounds fractional input | Validate canonical integer strings before SQL |
| 14 | A new Merkle tree per batch cannot give consistency proofs | One cumulative append-only tree |
| 15 | No record of which history the watchlist covers | Coverage ranges; missing means unknown, not "no transfers" |
| 16 | Data Protection keys, CSRF and session revocation unspecified; auth arrived in P5 | Specified in §15; deny-by-default from P1 |
| 17 | The API could be routed to a worker that had not caught up | `UNAVAILABLE` plus retry, and a minimum watermark per request |

---

## 2. Scope

| Release | Contents |
|---|---|
| **V1** | Synthetic ledger ingestion (API and bulk), graph queries, risk indicators, alerts with evidence, cases, roles, audit chain, Merkle log with signed checkpoints, console, production deployment |
| **V1.1** | Ethereum ERC-20 ingestion with coverage and reorgs, sanctions-list flags, Solidity anchoring |
| **V1.2+** | Shadow ML score, CSR snapshots, scale work (§18) |

**Users:** ingestion client, analyst, investigator, admin, auditor, operator.

**Non-goals:** payments or custody, balances, tokens or DeFi, identifying address owners, fraud probabilities, sanctions-compliance claims, real customer data, multi-tenancy, multi-region, partial reversals, reversing a reversal.

**Also required:** bulk import with quarantine and reconciliation report; hub handling; policy backtesting; reproduce-this-alert; operator CLI; synthetic data reset; dataset licences; rate and size limits.

---

## 3. Architecture

```
Browser ─HTTPS─► proxy ─► api  (SPA, REST, sessions, ingestion, cases)
                           │ gRPC + service token
                           ▼
                         graph (applier, scheduler, evaluator, C++ engine)
                           │
      chain (V1.1) ────────┤                  integrity (sealer, signer, anchor publisher)
      indexer, no keys     ▼                      │                      │
        │              PostgreSQL ◄───────────────┘                      │
        └── Ethereum RPC                                        Ethereum RPC (testnet)
```

| Service | Exposure | Handles | Holds keys | Memory limit |
|---|---|---|---|---|
| `api` | public | untrusted users | Data Protection certificate | 384 MB |
| `graph` | private | native code | none | 1024 MB (.NET heap capped) |
| `integrity` | private | own database | checkpoint and anchor keys | 192 MB |
| `chain` (V1.1) | private | untrusted RPC data | none | 256 MB |
| `postgres` | private | all durable state | | 768 MB |

Each role is separated by trust boundary: untrusted input never shares a process with signing keys. Limits are product targets. Keycloak and the observability stack add memory on top, so fitting one 8 GB VM is an assumption to measure in P7.

| Area | Choice |
|---|---|
| Engine | C++20, CMake presets, Ninja, GCC 13+ and Clang, GoogleTest, Google Benchmark, libFuzzer, ASan/UBSan/TSan |
| Backend | .NET 10 LTS, ASP.NET Core, EF Core + Npgsql, gRPC |
| Database | PostgreSQL 18 (19 is newly released [V]; upgrade later) |
| Frontend | React, TypeScript, Vite, Cytoscape.js |
| Chain | Solidity 0.8.x, Foundry, Nethereum, Anvil |
| Auth | Any OIDC issuer; Keycloak in Compose |
| Operations | Docker Compose, Caddy, OpenTelemetry Collector, Prometheus, Tempo, Grafana, pgBackRest |
| CI | GitHub Actions, container registry, Syft SBOM, Trivy, CodeQL |

---

## 4. Architecture decision records

| ADR | Decision | Alternatives rejected | Consequence | Evidence |
|---|---|---|---|---|
| 001 | C++20 engine behind a C ABI | recursive SQL, graph database, C++/CLI, separate C++ service | Real systems work; must justify itself in a benchmark | [H] P2 |
| 002 | .NET modular monolith, roles split by trust | microservices | Few deployables, clear boundaries | [A] |
| 003 | PostgreSQL is authoritative; event log in the same transaction; gapless version from a locked stream row | broker, logical decoding, transaction-ID watermark | Simple and correct; commits serialise per stream | [H] P3 |
| 004 | Streams `ledger`, `chain:1`, `reference`; state is a watermark vector | one global stream | Independent producers; every view names a vector | [A] |
| 005 | Separate apply, schedule and evaluate positions | one checkpoint | Survives crash and handover without lost alerts | [H] P3, P4 |
| 006 | Leases with fencing tokens in PostgreSQL | advisory locks, external coordinator | No new infrastructure | [V] locking, [H] P3 |
| 007 | Visibility intervals and as-of queries | mutate in place and rebuild | Past results reproducible; more memory | [H] P2 |
| 008 | Asset registry; raw amount 256-bit in storage, 128-bit in engine | int64; 256-bit engine | Rare oversized values are flagged, not lost | [V] EIP-20 |
| 009 | ABI returns immutable result handles | caller-sized buffers | One execution per query; one extra lifetime to manage | [A] |
| 010 | gRPC internally with a rotatable service token | HTTP/JSON, mTLS now | Typed contracts and deadlines; TLS when crossing hosts | [H] P1 |
| 011 | Cookie session for browsers, bearer tokens for machine clients | tokens in the SPA | CSRF defences needed; no tokens in the browser | [A] |
| 012 | Rules are C# with versioned JSON parameters | rule language, ML first | Explainable and testable | [A] |
| 013 | Evaluation bounded by work budgets, not time | deadlines | Same result on every run and architecture | [H] P4 |
| 014 | Watchlist ingestion with recorded coverage | full chain, third-party indexer | Affordable; results are an ego-network and must say so | [A] |
| 015 | One cumulative Merkle log, signed checkpoints, then on-chain anchors | tree per batch, attestation service | Inclusion and consistency proofs | [V] RFC 9162 |
| 016 | Signing keys live only in `integrity` | keys in `api` or `chain` | One more process | [A] |
| 017 | Compose reference deployment | Kubernetes | Single host, no high availability, stated plainly | [A] |
| 018 | Readers ship before writers | in-place event rewrites | Two releases to introduce a format | [A] |

**About the C++ engine:** a company would likely use PostgreSQL or an existing graph database at this size. It exists here for learning, time-respecting algorithms and reproducibility, and Phase 2 reports the benchmark either way.

---

## 5. Domain and data model

### Money and assets

- `assets(id, kind fiat|erc20, code, chain_id, contract_address, decimals 0-77)`; unique `code` for fiat, unique `(chain_id, contract_address)` for tokens. Decimals are immutable once used; a changed on-chain value raises an alert. Symbols are untrusted display text.
- Wire format is a string matching `^(0|[1-9][0-9]{0,77})$`. JSON numbers, signs, exponents, leading zeros and fractions are rejected **before** SQL.
- Stored `NUMERIC(78,0)`, `CHECK (0 <= amount <= 2^256-1)`. Read and written as `BigInteger` explicitly, because Npgsql's default for numeric is `decimal` [V].
- The engine computes in 128 bits (`lo`, `hi`). A larger value keeps its edge with an `AMOUNT_OUT_OF_RANGE` flag; amount rules report insufficient data. Nothing is truncated or saturated.
- ERC-20 zero-value transfers are valid [V], so chain transfers allow 0; the ledger requires more than 0. **Flow, path and exposure rules exclude zero-value edges by default**, since they can be used to fabricate links.
- Sums are checked. Ratio and tolerance maths use widening multiplication. No cross-asset sums, no FX, no floating point.

### Tables

| Group | Tables |
|---|---|
| Domain | `entities`, `accounts`, `relationship_observations`, `assets`, `transfers`, `visibility_intervals` |
| Ingestion | `ingestion_receipts`, `idempotency_keys`, `import_batches`, `quarantine` |
| Processing | `stream_heads`, `domain_events`, `stream_dispositions`, `leases`, `projection_checkpoints`, `evaluation_queue`, `compatibility_state` |
| Risk | `risk_policies`, `policy_activations`, `hub_entries`, `risk_evaluations`, `alerts`, `alert_evidence` |
| Workflow | `cases`, `case_notes`, `case_events`, `audit_events`, `audit_head` |
| Integrity | `integrity_leaves`, `checkpoints`, `signing_keys`, `anchors` |
| Chain | `chain_blocks`, `chain_cursors`, `watch_addresses`, `watch_coverage`, `address_flags` |
| Security | `sessions`, `data_protection_keys` |

| Table | Key columns and constraints |
|---|---|
| `transfers` | immutable: `id`, source, destination, `asset_id`, `amount`, `occurred_at`, `recorded_at`, `source_kind`, `source_system`, `external_id`, `content_hash`, `reverses_transfer_id`; chain: `chain_id`, `block_number`, `block_hash`, `tx_hash`, `transaction_index`, `log_index`. Unique `(source_system, external_id)`, unique `(chain_id, block_hash, log_index)`, unique `reverses_transfer_id` |
| `visibility_intervals` | `subject_id`, `stream_id`, `from_version`, `to_version` (null = open); at most one open per subject. Subjects: transfers, relationships, policy activations, hub entries, address flags, coverage ranges |
| `domain_events` | `event_id`, `stream_id`, `version`, `type`, `schema_version`, `payload_bytes`, `trace_id`; unique `(stream_id, version)`; insert only |
| `leases` | `name`, `owner_id`, `fencing_token`, `expires_at` |
| `projection_checkpoints` | `(projector, stream_id)` → `scheduled_version` |
| `evaluation_queue` | PK `(account_id, window_bucket)`: `dirty_gen`, `done_gen`, `required_watermark`, `done_watermark`; never deleted |
| `risk_evaluations` | subject, rule, policy and algorithm version, window, trigger and generation (unique together), `watermark`, `score`, `contributions`, `evidence_hash`, `truncated`, `insufficient_data`; insert only |
| `alerts` | `dedup_key`, subject, `state`, `latest_evaluation_id`, `previous_alert_id`, `row_version`; unique `dedup_key` among open alerts |

### Idempotency and provenance

- Keys are scoped `(client_id, key)` with a request hash; a different body returns 409.
- The same `(source_system, external_id)` with identical content returns the existing record; different content returns 409.
- Every record carries its source, receipt or batch, ingesting principal and time.
- A relationship observation has type, ends, source, `observed_at`, validity period, state (observed, verified, disputed) and evidence reference. Corrections supersede; nothing is overwritten. Ownership is never inferred from a shared device or address, and traversals use transfers only unless relationship types are requested.

### Events

```json
{ "schemaVersion": 1, "eventId": "0192f0c1-7a10-7000-8000-000000000001",
  "streamId": "ledger", "streamVersion": 12, "type": "TransferRecorded",
  "recordedAt": "2026-12-28T10:00:00Z",
  "payload": { "transferId": "0192f0c1-7a10-7000-8000-000000000002",
    "sourceAccountId": "0192f0c1-7a10-7000-8000-000000000003",
    "destinationAccountId": "0192f0c1-7a10-7000-8000-000000000004",
    "assetId": "0192f0c1-7a10-7000-8000-000000000005",
    "amountBaseUnits": "125000", "occurredAt": "2026-12-28T09:59:00Z" } }
```

`TransferReversed` carries the new transfer plus `reversesTransferId`. A chain commit is one event, so a reorg applies atomically:

```json
{ "schemaVersion": 1, "streamId": "chain:1", "streamVersion": 456,
  "type": "ChainSegmentApplied",
  "payload": {
    "retracted": ["6f9b1c3e-2d4a-5b7c-8e9f-0a1b2c3d4e5f"],
    "added": [ { "transferId": "...", "sourceAccountId": "...", "destinationAccountId": "...",
      "assetId": "...", "amountBaseUnits": "250000000", "occurredAt": "2027-09-01T09:47:11Z",
      "chain": { "chainId": 1, "blockNumber": "27000000", "blockHash": "0x...",
        "transactionHash": "0x...", "transactionIndex": 14, "logIndex": 203 } } ],
    "cursor": { "blockNumber": "27000000", "blockHash": "0x..." } } }
```

Other fields (`eventId`, `recordedAt`) as above. Each event carries every ID the graph needs, so streams have **no ordering dependency**: accounts and asset indexes are created on first sight.

| Stream | Event types (V1 unless marked) |
|---|---|
| `ledger` | `TransferRecorded`, `TransferReversed`, `TransfersImported`, `RelationshipObserved`, `RelationshipSuperseded` |
| `chain:1` (V1.1) | `ChainSegmentApplied` |
| `reference` | `RiskPolicyActivated`, `HubListChanged`, `AddressFlagsChanged` (V1.1) |

Entities, accounts and assets are read from tables when needed; they do not change the graph until a transfer or relationship refers to them. **Rules may not read any mutable attribute from those tables.** Anything that can change a result (policy activation, hub entry, address flag, coverage range) arrives by event and has visibility intervals. `ChainSegmentApplied` also carries coverage changes.

### Schema evolution and rollback

- Events are never rewritten. Old versions are upcast on read.
- Release N learns to read a new version; release N+1 writes it, behind a flag.
- First use records a minimum reader version in `compatibility_state`. An older image refuses to start below it, with a clear message.
- Unknown type or version halts that stream.
- Database changes use expand then contract; contraction waits until the previous release is no longer a rollback target. CI runs the previous release's tests against the new schema.

UUIDv7 for new records; deterministic UUIDv5 for chain addresses and transfers. Database roles `migrator`, `api`, `graph`, `integrity`, `chain`; no `UPDATE` or `DELETE` on events, evaluations, leaves or audit entries.

---

## 6. Write path

One transaction: authorise, validate, record idempotency key, insert records and intervals, lock the stream head **last**, assign the version, insert the event, commit, acknowledge. Every graph-affecting change goes through this path; direct SQL edits are not supported. Bulk import puts many records in one event, with a size cap.

---

## 7. Processing, scheduling and handover

### Three positions

| Position | Where | Who | Meaning |
|---|---|---|---|
| `applied` | memory, per instance | every `graph` instance | events in this graph |
| `scheduled` | durable, per stream | lease holder | events whose effects are queued for evaluation |
| `done_gen` | durable, per queue row | lease holder | evaluations completed |

- **Applier:** `LISTEN/NOTIFY` hint plus 1 s poll. Each event applies as one atomic batch.
- **Scheduler:** reads events from `scheduled + 1`, up to what is applied. For each changed edge it marks both end accounts (`dirty_gen + 1`, required watermark raised) and advances `scheduled` in the same fenced transaction. A reference event (flag or policy) marks the accounts it affects, or starts a durable backfill.
- **Evaluator:** takes rows where `dirty_gen > done_gen`, reads `dirty_gen` and `required_watermark` together, waits until `applied` covers that watermark, and only then pins a view that covers it. From each marked account it finds affected subjects in **both** the previously evaluated view and the current one, so retractions reach the right subjects. It writes evaluations and alerts and sets `done_gen` to the generation it read, in one fenced transaction. A later mark leaves the row dirty.
- A new holder evaluates nothing until `applied` covers every stream's `scheduled`.

### Fencing

Each fenced transaction, under `READ COMMITTED`, first locks the lease row with `SELECT ... FOR UPDATE`, then checks the token and `expires_at > clock_timestamp()`. `now()` is unusable here because it is frozen at transaction start [V]. Statement, idle-in-transaction and transaction timeouts end a paused holder's session so takeover is not blocked. Takeover increments the token. Leases: projector, sealer, anchor publisher, chain indexer. Lock order everywhere: lease, then `audit_head`, then stream head.

### Handover

- Every instance builds and tails its own graph. Only the lease holder writes.
- **Ready does not require the lease**, or a rolling upgrade would deadlock.
- Ready means every stream is caught up, or explicitly halted and reported stale.
- A not-ready worker answers `UNAVAILABLE`; the API uses the DNS resolver with round-robin [V] and retries [H].
- The console echoes the last watermark it saw as the minimum for its next request; a lagging worker refuses, so a user never sees the graph go backwards.
- `SIGTERM` releases the lease. Correctness never depends on it.

### Startup and recovery

In one `REPEATABLE READ` transaction: read stream heads, then bulk-load accounts, relationships, transfers, policy activations, hub entries, address flags, coverage ranges and **all intervals, open and closed**, with COPY; then tail. A required test shows bootstrap and full event replay give the same graph hash and the same reference data at the same watermark.

**Graph hash:** SHA-256 computed in .NET over canonical records exported by the engine, sorted by external ID, with fixed little-endian encoding and intervals included.

**Poison event or gap:** the stream halts and reports stale; other streams continue. Preferred fix is new code. Otherwise an operator writes an audited `stream_dispositions` row **and** the correcting interval changes in one transaction, so replay and bootstrap agree.

---

## 8. Graph semantics

- **Order:** `(occurred_at, order key, external ID)`; the chain order key is `(block_number, transaction_index, log_index)`, zero off-chain. Internal dense IDs never decide ties.
- **Time-respecting hop:** on the same chain, a strictly later order key (this covers one block or transaction); otherwise a strictly later `occurred_at`. Equal times across sources have no order.
- **Visibility:** an edge is in view `W` if some interval contains `W` for its stream. A re-canonicalised block opens a new interval.
- **Reversal:** the original and the reversal are linked. From that version both are excluded from flow, path and cycle rules, and remain visible as evidence.
- **Components and SCC** are computed on the filtered view and cached by `(view, filter)`. Nothing is maintained incrementally.
- **Path search** keeps Pareto labels of arrival order and hop count per node. Amount constraints break dominance, so those searches enumerate under a budget.
- **Hubs:** degree is measured in the view; configured hubs come from the `reference` stream. Hubs are not expanded unless asked. Mint and burn are not counterparties.
- **Coverage:** an unwatched chain address shows only edges to watched ones, and results say so.

---

## 9. C++ engine and ABI

**Storage:** dense `uint32` IDs; struct-of-arrays edge columns; interval side table; out and in adjacency sorted as in §8, with a small tail for late inserts. Roughly 120 bytes per edge [H].

**Build order:** neighbourhood → shortest path, components, SCC → time-respecting paths and cycles (length ≤ 6) → fan-in, fan-out, scatter-gather, gather-scatter, pass-through, splitting, shared counterparty → exposure to flags.

**Concurrency:** one writer, many readers (`std::shared_mutex`); query budgets bound how long a writer waits. Immutable snapshots only if profiling shows contention.

**Limits:** interactive queries take a deadline, cancel handle and budgets and may return partial results marked truncated. **Risk evaluation uses work budgets only**; a cancelled or timed-out evaluation stores nothing and retries.

**Atomicity:** validate and reserve before applying; an unexpected failure poisons the graph, which is rebuilt.

### ABI contract

```
tg_abi_version   tg_layout_info
tg_graph_create / destroy / apply_batch / stats
tg_query_neighborhood / paths / cycles / components / features / export
tg_result_info / copy_nodes / copy_edges / copy_paths / destroy
tg_cancel_create / request / destroy
```

| Rule | Detail |
|---|---|
| Types | fixed width only; no `bool`, `enum`, `size_t`, bitfields or `__int128`; amounts are two `uint64` |
| Structs | start with `struct_size`, `version`; explicit zeroed padding; size and offsets asserted on x64 and ARM64, and checked by .NET at startup |
| Views | every query takes a watermark vector |
| Errors | status code plus a caller-owned `tg_error` per call; all exceptions caught, including allocation failure |
| Inputs | copied by the engine; never retained |
| Outputs | immutable `tg_result` owned by the caller until destroyed; copies go into caller buffers |
| Threads | queries concurrent with each other; apply exclusive; cancel from any thread |
| Lifetime | graph, result and cancel handles are `SafeHandle`s |
| Versioning | major must match; minor adds only |
| Limits | ID exhaustion and memory budget are explicit errors |
| Build | hidden symbol visibility, little-endian only, compiled in the runtime image's distribution; no callbacks |

---

## 10. Risk intelligence and reproducibility

- Score is integer points 0-100 with per-rule contributions: a review priority, not a probability.
- Every evaluation stores policy, algorithm version (engine and rules), window, watermark vector, contributions, evidence transfer IDs and paths, truncation and insufficiency flags, and an explanation.
- Flags, policy, hub lists, coverage and relationships are all read **as of the same view**.
- A **window bucket** is only a scheduling and dedup key. Evaluation looks back the full policy window, and a changed edge marks every bucket whose window could contain it, so patterns that cross a bucket boundary are not missed.
- Late data re-evaluates windows that could contain it. Old evaluations remain.
- **Alerts:** key is rule, subject, window bucket and major policy version. New evidence attaches to an open alert. Materially new evidence on a closed one opens a linked alert. Withdrawn evidence (reversal or reorg) flags the alert; it never changes an analyst's decision.
- **Reproduce** rebuilds the recorded view and is identical under the same algorithm version, on either architecture [H]. After an upgrade it shows both versions and the differences.
- **Evaluation data:** seeded generator with labelled typologies and hard negatives; held-out seeds; precision, recall and alert volume per typology. Optional IBM AML-Data (CDLA-Sharing-1.0: fetched by script, not committed).

---

## 11. Blockchain ingestion (V1.1)

- **Watchlist:** `eth_getLogs` filtered by sender and recipient topics (two queries, merged), allowlisted tokens only.
- **Accept** only if the emitter is allowlisted, topic0 is `Transfer` and there are exactly 3 topics.
- **Keep** block number and hash, transaction hash and index, log index, raw `uint256`. Time comes from the block header.
- **Identity** `(chain_id, block_hash, log_index)`. The `external_id` includes the block hash, so a transaction re-included in another block does not collide.
- **Coverage:** `watch_coverage` records address and block ranges. Adding an address starts a resumable backfill. A gap is shown as unknown, never as "no transfers".
- **Step 1, finalized only:** bounded ranges; every log's block hash is checked against the header.
- **Step 2, near head:** fetch by `blockHash`, which prevents a reorg swapping blocks between calls [V]; follow parent hashes; walk back to the common ancestor; emit one `ChainSegmentApplied`.
- **Reconciliation:** resample finalized ranges from a second provider. Differences alert and never delete. A conflicting finalized hash halts the indexer.
- **RPC is untrusted:** chain ID check, adaptive ranges, backoff, response limits.
- **Out of scope:** internal ETH transfers (need traces). ETH transfer logs planned in EIP-7708 are excluded by the allowlist until added deliberately.
- **Flags:** OFAC SDN digital-currency addresses with source and list date, shown as "listed by OFAC as of <date>". Not exhaustive; never a finding of guilt.

---

## 12. Integrity, cryptography and anchoring

1. **Audit chain:** each entry hashes its predecessor and its stored bytes, ordered by a locked `audit_head` row.
2. **Merkle log:** one `integrity` sealer appends leaves for audit entries and domain events to a single append-only tree using RFC 9162 leaf and node hashing, with inclusion and consistency proofs [V]. The ingestion path takes no extra lock.
3. **Signed checkpoints:** ECDSA P-256 over log ID, epoch, tree size, root, time and key ID, in a fixed encoding, copied off the host.
4. **Anchors (V1.1):**

```solidity
contract AnchorRegistry {
    struct Anchor { uint64 sequence; bytes32 root; uint64 treeSize; }
    event Anchored(bytes32 indexed logId, uint64 sequence, bytes32 root, uint64 treeSize);
    function anchor(bytes32 logId, uint64 sequence, bytes32 root, uint64 treeSize) external; // writer only; sequence = latest + 1
    function latest(bytes32 logId) external view returns (Anchor memory);
    function setWriter(address writer) external;                                             // owner only
}
```

- **Idempotent publishing:** persist the signed transaction and nonce **before** broadcasting. After a restart, compare the on-chain sequence and root. Re-check after finality.
- **Keys:** private keys are mounted only into `integrity`. Public keys are retained with validity periods; a new key is endorsed by the old. A compromised key's later checkpoints are distrusted unless anchored before the compromise.
- **Verifier CLI:** takes a database export and a public key pinned **out of band**; checks the audit chain, leaf bytes, consistency between checkpoints, signatures and anchors.
- **After a database restore:** stop every worker first, compare with the off-host checkpoint and start a new, recorded epoch with a new `logId`. Watermarks carry the epoch, so a console cannot reuse one from the lost history.
- **Limit:** tampering before sealing is not detected. Sealing lag and checkpoint interval are measured and published.
- Only roots go on-chain. Anchoring never blocks ingestion.

### Future ML

Gradient-boosted trees on engine features, strict time split, compared with rules (PR-AUC, precision at k). ONNX **shadow score** only if it wins. Graph neural networks are a later research spike.

---

## 13. API contracts

| Endpoint | Role |
|---|---|
| `POST /api/v1/entities`, `/accounts`, `/relationships` | ingest |
| `POST /api/v1/transfers`, `/transfers/batch`, `/transfers/{id}/reversals` | ingest |
| `GET /api/v1/transfers/{id}`, `/receipts/{id}` | analyst |
| `GET /api/v1/graph/neighborhood`, `/graph/paths`, `/graph/status` | analyst |
| `GET /api/v1/alerts`, `/alerts/{id}`, `/evaluations/{id}`; `POST /evaluations/{id}/reproduce` | analyst |
| `POST /api/v1/cases`, `PATCH /cases/{id}`, `POST /cases/{id}/notes`, `GET /cases/{id}/evidence` | investigator |
| `GET, POST /api/v1/risk-policies`, `/hubs`, `/assets`, `/watchlists` | admin |
| `GET /api/v1/audit`, `/audit/{id}/proof`, `/checkpoints` | auditor |
| `GET /health/live`, `/health/ready` | infrastructure |

RFC 9457 errors with trace ID; cursor pagination; 409 on idempotency conflicts. Graph replies carry `watermark`, `stale`, `truncated`, `coverage`, `limitsApplied`; unavailable is an error, never an empty graph. Cases use a row version; closing needs a disposition and rationale. Internal contract `trustgraph.v1.GraphQuery` (protobuf) with `GetNeighborhood`, `FindPaths`, `GetStatus` and `ReproduceEvaluation`, each taking a minimum watermark and a deadline; public OpenAPI; events JSON Schema. Breaking changes fail CI.

---

## 14. Observability

OpenTelemetry traces from request to event, apply, native call, alert and case. Metrics: ingestion, stream lag per position, queue depth, lease changes, native latency and truncation, engine memory, rebuild time, RPC errors, coverage gaps, sealing lag, checkpoint and anchor age, database pool, backup age. Alerts on halted stream, lag over 60 s, queue growth, quarantine growth, stale backup. Telemetry and health endpoints carry no sensitive values.

---

## 15. Security

| Area | Controls |
|---|---|
| Authentication | OIDC code flow with PKCE; machine clients use client-credentials bearer tokens; no own password store |
| Sessions | `__Host-` cookie, Secure, HttpOnly; server-side sessions with idle and absolute timeout and revocation on role change |
| CSRF | antiforgery token header on unsafe cookie requests, SameSite, Origin check |
| Key persistence | Data Protection keys in PostgreSQL, encrypted with a certificate, fixed application name [V] |
| Authorization | deny by default; role matrix tested per endpoint; object checks (an investigator changes only their assigned cases); auditor read-only |
| Service calls | token compared in constant time, current and previous accepted during rotation; TLS when crossing hosts |
| Abuse | size, depth and rate limits; bounded concurrent native queries |
| Untrusted data | schema and range checks, output encoding of token names, CSV formula escaping |
| Native code | sanitizers, ABI and parser fuzzing, separate process |
| Supply chain | lock files, pinned actions and digests, SBOM, scans, secret scanning, dependency approval |
| Privacy | no names attached to addresses, ever |

Security testing starts in P1 and grows each phase; OWASP ASVS 5.0 Level 2 is the checklist, with no certification claim. Each phase updates the threat model.

---

## 16. Deployment and operations

| Need | Contract |
|---|---|
| Images | OCI, amd64 and ARM64, non-root, digest-pinned, SBOM and scan |
| Configuration | environment variables; secrets as `*_FILE` mounts; validated at startup, fail fast |
| Database | any PostgreSQL 18, TLS supported |
| Internal address | `GRAPH_GRPC_ADDRESS`, full URL |
| Migrations | one-shot `migrate` container with the migrator role |
| Health | live = process works; ready = 503 until caught up |
| State | only PostgreSQL is stateful |

**Compose:** `caddy`, `migrate`, `api`, `graph`, `integrity`, `postgres` (with pgBackRest in its image), `keycloak`; profiles `chain` and `observability`; memory limits, restart policies, private networks, file secrets. Keycloak keeps its state in its own database on the same server, and an external OIDC issuer can replace it. One host, **no high availability**.

**CI:** format, lint, GCC and Clang builds, unit, sanitizers, fuzz smoke, PostgreSQL integration, handover, contract compatibility, previous-release compatibility, frontend, Foundry, dependency and secret scans. Native or database tests may not be silently skipped.

**Release:** build → scan → push by digest → back up → migrate → roll → verify.

**Upgrade:** a script starts a second `graph`, waits for ready, then stops the old one [H]. An `api` restart causes seconds of downtime; clients retry.

**Rollback:** previous digests, refused below the minimum reader version.

**Backups:** pgBackRest base backups and WAL archiving, encrypted, off host; secrets and certificates backed up separately. Process failures lose no accepted data; host loss can lose up to the recovery point. RPO 15 min and RTO 60 min are claimed only when a drill shows them.

---

## 17. Failures, testing and performance

| Failure | Expected behaviour |
|---|---|
| Duplicate or concurrent retry | one record, same receipt |
| Crash after commit | retry returns the receipt |
| Crash before, during or after evaluation | queue row stays dirty; no lost or duplicate alert |
| Stalled old worker | fenced write rejected |
| Native crash | `graph` rebuilds; `api` stays up and says unavailable |
| Poison event | stream halts; audited disposition |
| Database down | clear ingestion failure, no false acknowledgement |
| Reversal or late data | re-evaluated; history kept |
| Oversized or zero amount | preserved, flagged or excluded as in §5 |
| Huge query | capped and marked truncated |
| Memory budget reached | new batches refused with an alert |
| RPC lies or lags | checks, backoff, visible lag |
| Reorg, including back again | intervals open and close; hash equals fresh build |
| Publisher crash mid-broadcast | same transaction rebroadcast |
| Tampered row | verifier reports it |
| Host lost | restore, new epoch, rebuild |

### Handover suite

H1 normal overlap, ready without lease · H2 holder `SIGKILL` mid-batch · H3 holder paused past expiry, write rejected, takeover not blocked · H4 holder loses the database · H5 queued work and `scheduled` behind `applied` · H6 new version never ready · H7 rollback after newer events, within and beyond compatibility · H8 ingestion and queries throughout, no watermark going backwards.

In P3 each passes only with a graph hash equal to a fresh rebuild and correct `scheduled` positions and queue rows. P4 adds H5 and reruns H1-H8, also requiring no lost or duplicate alerts.

**Testing:** engine fixtures, property and fuzz tests; **differential tests against a naive C# reference graph written by B**; real-PostgreSQL integration; authorization matrix; end to end from ingestion to proof.

### Targets (hypotheses) on 2 vCPU, 8 GB

| Measure | Target |
|---|---|
| Dataset | 100K nodes, 1M edges, skewed |
| 2-hop query (≤500 nodes, ≤2K edges), 10 concurrent | engine p95 ≤ 20 ms; API p95 ≤ 250 ms |
| Ingestion | 100 events/s for 10 min; ack p95 ≤ 300 ms |
| Projection lag | p95 ≤ 5 s |
| Rebuild at 1M edges | ≤ 120 s |
| `graph` memory | ≤ 700 MB |

---

## 18. Future scale (only when measured)

CSR base plus delta → parallel traversals → more read workers → time partitioning → Kubernetes, high availability or multi-region → broker → partitioned graph or tenants → own Ethereum node or bulk datasets.

---

## 19. Repository

```
trust-graph/
  engine/{include,src,abi,tests,fuzz,benchmarks}
  backend/src/{Domain,Application,Infrastructure,Contracts,Native,Api,GraphWorker,IntegrityWorker,ChainWorker,Cli}
  backend/tests/{Unit,Integration,Contract,Differential,Handover,Security}
  chain/{contracts,test}
  frontend/
  contracts/{openapi,proto,events,abi,fixtures}
  tools/{synthetic-data,verifier}
  deploy/{docker,compose}
  docs/{architecture,adr,runbooks,benchmarks,risk-rules,phases,threat-model}
  .github/workflows/  .devcontainer/  CLAUDE.md  README.md
```

---

## 20. Ownership and way of working

| Component | Owner | Required reviewer's part |
|---|---|---|
| Engine, ABI, interop, graph algorithms | A | B writes the reference graph |
| Projector, gRPC service, graph features | A | B writes lease and handover tests |
| Graph explorer | A | B reviews accessibility and API use |
| Chain indexer, coverage, reorgs | A | B writes chain tables and metrics |
| Solidity contract | A | B writes invariant tests |
| Domain, database, API, event log, leases | B | A writes engine-facing contract tests |
| Auth, cases, audit, risk policy | B | A writes authorization negative tests |
| Sealer, signer, publisher, verifier | B | A reviews proofs and writes tamper tests |
| Console shell | B | A reviews |
| CI, images, Compose, backups, releases | B | A owns native and ARM64 parts |

### Phase protocol (used for every phase)

1. **Objective and concepts** explained first.
2. **Why** each technology, data structure and pattern; **alternatives and trade-offs** compared.
3. **Detailed implementation plan**, approved before code.
4. **Walkthrough** of code, responsibilities and execution flow.
5. **Tests, failure drills, a debugging exercise and performance notes.**
6. **Shared understanding:** each explains the other's component and its main failure without notes, and has reviewed and changed something in it.
7. **Acceptance** verified with evidence, recorded in `docs/phases/`.

One phase at a time. Protected `main`, short branches, every PR reviewed by the other. **Done** means tested, bounded, error paths handled, documented, green CI.

---

## 21. Roadmap

Hours are human estimates for the two of you, including explanation and review. Weeks assume about 13.5 h each from 28 December 2026, one phase at a time, with the busier person setting each phase's length. **Re-estimate from actual hours after P2.**

| Phase | Weeks | A h | B h |
|---|---|---|---|
| P0 Contracts and setup | 1-2 | 30 | 30 |
| P1 Walking skeleton and security baseline | 3-5 | 38 | 44 |
| P2 Engine and domain core | 6-11 | 72 | 68 |
| P3 Processing and handover | 12-15 | 62 | 63 |
| P4 Risk and evidence | 16-20 | 58 | 62 |
| P5 Workflows and integrity log | 21-25 | 44 | 60 |
| P6 Console | 26-28 | 46 | 36 |
| P7 Hardening and operations | 29-32 | 44 | 50 |
| P8 V1 release | 33-34 | 28 | 34 |
| **Core V1** | **~34 (31-39)** | **422** | **447** |
| C1 Chain ingestion and coverage | 35-38 | 58 | 30 |
| C2 Reorgs, flags, reconciliation | 39-42 | 46 | 28 |
| C3 Anchoring and V1.1 release | 43-45 | 30 | 48 |
| **Total** | **~45 (41-51)** | **556** | **553** |

About 1,100 hours: **V1 around late August 2027, V1.1 around early November 2027.** If work moved freely between the two inside each phase, the best case would be about 32 and 41 weeks. v1.1 estimated 880 hours; the rise is the corrections, the teaching protocol and earlier security work.

Order: `P0 → P1 → P2 → P3 → P4 → P5 → P6 → P7 → P8 → C1 → C2 → C3`. Inside a phase, A and B work in parallel, with these handoffs (agree the interface in the phase plan and work against a fake until it lands):

- **P1:** A's service needs B's Compose and token settings; B's end-to-end test needs A's library.
- **P2:** A's differential tests need B's reference graph and generator.
- **P3:** A's applier needs B's event log; B's scheduler needs A's applied position.
- **P4:** B's evaluator needs A's temporal queries and features.
- **P5:** A's tamper tests need B's sealer.
- **P6:** A's explorer needs B's console shell and sign-in.
- **C1-C2:** B's coverage API and reconciliation need A's coverage records.
- **C3:** B's publisher needs A's contract interface.

### P0: Contracts and setup
- **Goal:** agree meaning before code.
- **A:** dev container; graph semantics; ABI header; fixtures (same-block order, temporal cycles, window edges, reversal, reorg flip-back, uint256, zero).
- **B:** repository and CI shell; data model; event and API schemas; threat model; lease and queue state diagrams.
- **Tests:** fixtures validate; header compiles as C and C++.
- **Debug exercise:** find the planted errors in a fixture by hand.
- **Done when:** both sign contracts and ADRs; clean checkout builds on both machines.
- **Learn:** A: ABI design, ordering. B: invariants, state modelling, threat modelling.

### P1: Walking skeleton and security baseline
- **Goal:** one request through every layer, authenticated.
- **A:** one engine function; shared library on both architectures; `SafeHandle`; gRPC service.
- **B:** endpoint, table, `migrate`, Compose, OIDC, deny-by-default, Data Protection, antiforgery, CI scans.
- **Tests:** API → PostgreSQL → worker → C++ and back; 401, 403 and CSRF rejection; experiments E1-E3 (§23).
- **Debug exercise:** diagnose a deliberately mismatched struct layout.
- **Done when:** clean `docker compose up` works on amd64 and ARM64.
- **Learn:** A: CMake, linking, P/Invoke. B: hosting, OIDC, cookies, multi-stage images.

### P2: Engine and domain core
- **Goal:** correct graph and correct money, independently.
- **A:** multigraph, intervals, as-of views, result handles, cancellation, neighbourhood, paths, components, SCC, benchmarks.
- **B:** domain, assets, transfers, reversals, idempotency, import with quarantine and reconciliation report, synthetic data reset (recreates the database, since events and audit rows are insert-only), reference graph, generator.
- **Tests:** differential, sanitizers, numeric edges, concurrent duplicates, role matrix.
- **Debug exercise:** track down a seeded use-after-free with ASan.
- **Done when:** engine matches the reference graph on random graphs; SQL comparison published.
- **Cut line:** SCC.
- **Learn:** A: memory layout, algorithms, profiling. B: constraints, transactions, exact numerics; graph traversal from the reference graph.

### P3: Processing and handover
- **Goal:** survive every restart without losing or repeating work.
- **A:** applier, bootstrap, graph hash, readiness, rebuild command.
- **B:** event log, leases, fencing, scheduler and queue, compatibility guard, operator CLI (stream state, dispositions, rebuild), upgrade script, lag metrics.
- **Tests:** H1-H4, H6-H8; native abort; gap; poison disposition; bootstrap equals replay; H7 compatibility.
- **Debug exercise:** find why a paused holder blocks takeover with timeouts disabled.
- **Done when:** every test converges to the fresh-build hash with correct positions and queue rows.
- **Cut line:** binary snapshots.
- **Learn:** A: recovery, determinism. B: isolation levels, locks, fencing, clocks.

### P4: Risk and evidence
- **Goal:** explainable, reproducible alerts.
- **A:** temporal paths and cycles, patterns, evidence paths, work budgets.
- **B:** policies, evaluator, generations, scoring, alerts, reproduce, policy backtesting, scenarios.
- **Tests:** typologies and hard negatives; H5, then H1-H8 again with alert checks; kills around alert commit; cross-architecture golden results; retraction reaches the right subjects.
- **Debug exercise:** explain a missing alert from queue rows and watermarks.
- **Done when:** every alert reproduces and cites real transfers.
- **Cut line:** scatter-gather and gather-scatter.
- **Learn:** A: temporal search, determinism. B: idempotent evaluation, detector metrics.

### P5: Workflows and integrity log
- **Goal:** auditable human decisions.
- **A:** tamper tests, authorization negatives, proof review.
- **B:** roles, sessions and revocation, cases, audit chain, sealer, Merkle log, signed checkpoints, verifier core, key rotation.
- **Tests:** role matrix; edit, delete, insert and truncate tampering; rotation; session revocation.
- **Debug exercise:** locate a tampered entry using only proofs.
- **Done when:** a case closes with a verifiable record.
- **Learn:** A: Merkle proofs, attack testing. B: audit design, signatures, key management.

### P6: Console
- **Goal:** usable investigation from ingestion to disposition.
- **A:** explorer, time slider, evidence highlighting, coverage and truncation display, node caps.
- **B:** sign-in, alert queue, cases, imports.
- **Tests:** browser end to end; accessibility; CSRF and XSS checks.
- **Debug exercise:** find a rendering or memory regression with browser profiling.
- **Done when:** the full demo works in the UI.
- **Cut line:** operations screens.
- **Learn:** A: large-graph rendering. B: session UX, error states.

### P7: Hardening and operations
- **Goal:** prove limits and recovery.
- **A:** fuzz campaigns, load and memory profiles, justified optimisation.
- **B:** ASVS review, observability stack, backups and point-in-time recovery, upgrade and rollback scripts.
- **Tests:** §17 targets and failures; restore with new epoch.
- **Debug exercise:** diagnose an injected slow query from traces alone.
- **Done when:** no open critical or high issue; measured results recorded.
- **Learn:** A: profilers, percentiles. B: tracing, recovery.

### P8: V1 release
- **Goal:** someone else can deploy and recover it.
- **A:** release images, drills, benchmark report.
- **B:** production Compose, TLS, secrets, runbooks.
- **Tests:** H1-H8 on a clean Linux VM from any provider.
- **Debug exercise:** timed incident drill from the runbooks.
- **Done when:** §22 passes, with each runbook performed by the developer who did not write it.
- **Learn:** both: release engineering and incident practice.

### C1: Chain ingestion and coverage
- **Goal:** real data, honestly bounded.
- **A:** RPC client, decoder, watchlists, finalized indexing, backfill. **B:** chain tables, quarantine, coverage API, metrics.
- **Tests:** fake and recorded RPC; re-run adds nothing; experiment E10; compare a sample with a second provider.
- **Debug exercise:** find a silently missing block range.
- **Done when:** coverage and counts reconcile.
- **Learn:** A: ABI decoding, finality. B: cursors, data completeness.

### C2: Reorgs, flags, reconciliation
- **Goal:** history that can change and stay correct.
- **A:** head following, segment replacement, exposure. **B:** sanctions import, provenance, reconciliation job, UI wording.
- **Tests:** forced Anvil reorgs including flip-back; H2 during a segment.
- **Debug exercise:** trace one transfer through two canonicality changes.
- **Done when:** hash equals a fresh build of the canonical chain.
- **Learn:** A: fork choice. B: provenance and careful risk language.

### C3: Anchoring and V1.1 release
- **Goal:** third-party evidence of integrity.
- **A:** Solidity contract, unit, fuzz and invariant tests, Slither. **B:** publisher, nonce handling, verifier extension, release.
- **Tests:** crash at each publishing step; altered row detected.
- **Debug exercise:** recover a stuck testnet transaction.
- **Done when:** the verifier passes end to end from a fresh export.
- **Cut line:** public testnet (keep Anvil).
- **Learn:** A: Solidity, gas, contract testing. B: transaction lifecycle, key handling.

---

## 22. Production-readiness criteria

- [ ] Fresh deploy from documented steps on a clean VM, amd64 and ARM64 images.
- [ ] H1-H8 pass; bootstrap, replay and reconciliation hashes agree.
- [ ] Role matrix, CSRF, session and tamper tests pass; no unaccepted critical or high finding.
- [ ] Alerts reproduce; evidence traces to source records.
- [ ] Upgrade, rollback and restore drills performed, with measured RPO and RTO.
- [ ] Dashboards, alerts and runbooks used in an incident drill.
- [ ] Benchmarks published with hardware, seed and workload.
- [ ] Limits stated: synthetic off-chain data, watchlist coverage, single host, no compliance claim.
- [ ] Both developers pass the shared-understanding check for every phase.

---

## 23. Evidence register

**Verified:** ERC-20 amounts are `uint256` and zero-value transfers count; `eth_getLogs` accepts `blockHash` (EIP-234); RFC 9162 leaf and node hashing with inclusion and consistency proofs; PostgreSQL `now()` versus `clock_timestamp()` and row-lock behaviour; Npgsql reads numeric as `decimal` unless `BigInteger` is requested; ASP.NET Core can persist Data Protection keys through EF Core with certificate protection, and supports an antiforgery header and gRPC DNS round-robin. The ASP.NET pages were current documentation, not .NET 10 specific.

**Assumptions:** about 13.5 h a week each; a public repository, which keeps CodeQL and hosted ARM64 CI runners free; an 8 GB VM for release; Kestrel needs a separate port for cleartext gRPC and HTTP/1.1 (secondary source); pgBackRest stays maintained. It was announced unmaintained in April 2026 and resumed in May with sponsor funding; check its releases in P7 and use Barman if it has stalled.

**Hypotheses and where they are tested:**

| ID | Hypothesis | Phase |
|---|---|---|
| E1 | EF Core maps `NUMERIC(78,0)` to `BigInteger` cleanly (else raw Npgsql) | P1 |
| E2 | gRPC over cleartext on a second port behaves as expected | P1 |
| E3 | Retry with round-robin reaches another worker on `UNAVAILABLE` | P1, P3 |
| E4 | A Compose script can roll `graph` without failed queries | P3 |
| E5 | The engine beats recursive SQL on the target queries | P2 |
| E6 | About 120 bytes per edge | P2 |
| E7 | 1M-edge bootstrap within 120 s | P3 |
| E8 | Locked stream head sustains the ingestion target | P3 |
| E9 | Identical evaluation results on amd64 and ARM64 | P4 |
| E10 | Chosen RPC providers support `blockHash` filtering and needed ranges | C1 |

Also unverified: all hours, sizes and performance numbers; Ethereum upgrade timing and provider limits.

## Risks

| Risk | Response |
|---|---|
| 10 to 11 months part-time is long | V1 is a complete release; chain work is separable; cut lines; re-estimate after P2 |
| Uneven availability or exams | The shared-understanding rule lets either continue |
| Too much machinery before visible results | Walking skeleton in weeks 3-5; weekly demo |
| C++ learning curve | Simple structures first; sanitizers from day one |
| Weak evaluation on own synthetic data | Held-out seeds, hard negatives, stated limits |

## After approval

1. The v1.2 baseline is frozen. Changes need an ADR approved by both.
2. Only the **detailed Phase 0 implementation plan** is written, as a document.
3. Work stops there for your approval. No repository creation and no code before it.

For Phase 0 you will need to choose a repository location outside OneDrive (the current folder is empty, inside an unrelated git repository with no commits), and set up WSL2 tooling: this machine has no .NET SDK, CMake or Ninja, and only GCC 6.3.

## Sources

- [EIP-20](https://eips.ethereum.org/EIPS/eip-20), [EIP-234](https://eips.ethereum.org/EIPS/eip-234), [EIP-7708](https://eips.ethereum.org/EIPS/eip-7708), [RFC 9162](https://www.rfc-editor.org/rfc/rfc9162.html)
- PostgreSQL 18: [date/time functions](https://www.postgresql.org/docs/18/functions-datetime.html), [explicit locking](https://www.postgresql.org/docs/18/explicit-locking.html); [PostgreSQL 19 release](https://postgresql.org/about/news/postgresql-19-released-3449)
- [ASP.NET Core documentation](https://github.com/dotnet/aspnetcore.docs) (Data Protection, antiforgery, gRPC load balancing), [Npgsql type mapping](https://github.com/npgsql/npgsql/blob/main/docs/types/basic.md)
- [Cleartext HTTP/2 in Kestrel](https://startdebugging.net/2026/11/how-to-accept-http2-cleartext-h2c-in-kestrel-behind-nginx-on-dotnet-10/)
- [Synthetic AML transactions](https://arxiv.org/abs/2306.16424), [IBM AML-Data](https://github.com/IBM/AML-Data), [OFAC digital currency FAQ](https://ofac.treasury.gov/faqs/topic/1626)
- [OWASP ASVS](https://asvs.owasp.org/)
- [pgBackRest maintenance update](https://www.percona.com/blog/keeping-pgbackrest-open-healthy-and-community-driven/), [mailing-list thread](https://www.postgresql.org/message-id/CAFp7QwoRSy2dwF1j%3DyqX_AdQc05r2gpD89_L-EGVM%3DvN%2BaOE4A%40mail.gmail.com)
