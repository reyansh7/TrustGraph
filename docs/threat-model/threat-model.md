# Threat model

Phase 0 version. Each phase updates it. The checklist is OWASP ASVS 5.0 Level 2, with no claim of certification.

## What is being protected

| Asset | Harm if lost |
|---|---|
| Transfer and relationship history | wrong or hidden risk findings |
| Alerts, cases and decisions | a real person or organisation judged on false evidence, or disclosure of who is under review |
| Audit log, checkpoints and signing keys | changes cannot be proved |
| Sessions and client credentials | actions taken as someone else |
| Availability of ingestion and queries | work stops; late detection |

## Data flow and trust boundaries

```mermaid
flowchart LR
  subgraph internet["Internet: untrusted"]
    B["Browser"]
    M["Machine client"]
  end
  subgraph public["Public-facing"]
    X["proxy"]
    A["api"]
  end
  subgraph private["Private network"]
    G["graph, with the C++ engine"]
    I["integrity, holds signing keys"]
    CH["chain indexer, no keys"]
    DB[("PostgreSQL")]
  end
  subgraph external["External"]
    O["OIDC issuer"]
    R["Ethereum RPC: untrusted data"]
    T["Testnet for anchors"]
    S["Off-host checkpoints and backups"]
  end
  B -->|"HTTPS, session cookie"| X
  M -->|"HTTPS, bearer token"| X
  X --> A
  A -->|"gRPC, service token"| G
  A --> DB
  G --> DB
  I --> DB
  CH --> DB
  A --> O
  CH --> R
  I --> T
  I --> S
```

A boundary is crossed wherever an arrow leaves a box. Everything arriving across one is validated on the receiving side.

## Assumptions

- The host operating system is trusted. An attacker with root on it can read everything.
- A database superuser can change any row. The goal there is **detection** after sealing, not prevention.
- One host, no high availability. Losing the host is an outage.
- Off-chain data is synthetic and no address is attributed to a person.

## Threats

STRIDE: **S**poofing, **T**ampering, **R**epudiation, **I**nformation disclosure, **D**enial of service, **E**levation of privilege. Status **Now** means a control exists and is checked in this repository; **Planned** means it is a design.

| ID | Threat | STRIDE | Control | Phase | Test | Status |
|---|---|---|---|---|---|---|
| T1 | A stolen session or a cross-site request acts as a user | S E | `__Host-` HttpOnly cookie, server-side sessions with timeouts and revocation, antiforgery token, Origin check | P1 | unsafe request without token or from another origin is refused; revoked session fails | Planned |
| T2 | A machine client replays or floods ingestion | T D | idempotency keys per client, unique external IDs, size, batch and rate limits | P2 | concurrent duplicates make one record; over-limit requests get `429` or `413` | Planned (constraints: Now) |
| T3 | An investigator changes another's case | E R | object-level authorization, row version, audit entry per change | P5 | role matrix, including another investigator's case | Planned |
| T4 | Crafted input crashes or corrupts the engine | T D | validation before SQL and engine, fixed-width ABI, all exceptions caught, separate process | P2 | fuzzing and sanitizers on batch and query entry points | Planned (ABI layout: Now) |
| T5 | One query exhausts memory or CPU | D | hop, node, edge and work limits, deadlines, cancellation, bounded concurrency | P2 | worst-case hub query stays within its budget and is marked truncated | Planned |
| T6 | A stale worker writes after losing its lease | T | fencing token checked under a row lock with `clock_timestamp()`, transaction timeouts | P3 | pause a holder past expiry: its write is refused and takeover proceeds | Planned |
| T7 | A database user edits or truncates audit rows | T R | hash chain, Merkle log, signed checkpoints held off host, verifier with a key pinned out of band | P5 | edit, delete, insert and truncate are each reported | Planned |
| T8 | A signing key leaks | S T | key only in `integrity`, rotation endorsed by the old key; after compromise, only checkpoints with independent proof of age are trusted ([0034](../adr/0034-proof-of-age-before-anchors.md)) | P5 | a backdated checkpoint signed with the leaked key is rejected | Planned |
| T9 | The RPC provider lies or omits logs | T D | chain ID check, block-hash fetching, header checks, second-provider reconciliation, coverage ranges, halt on conflicting finality | C1 | recorded faulty responses; a gap shows as unknown, never as no transfers | Planned |
| T10 | A token name injects script or a spreadsheet formula | T E | output encoding, CSV formula escaping, names never used as identifiers | P6 | hostile names render as text and export inert | Planned |
| T11 | A secret is committed to the public repository | I | `.gitignore`, gitleaks over full history in CI | P0 | a canary value fails the `secrets` job | Now |
| T12 | A malicious dependency or action runs in CI or ships | T E | actions pinned by commit, base images by digest, downloaded tools by checksum, Python packages by version, read-only CI token, approval for new dependencies | P0, P7 | review of every dependency change; scans and SBOM from P7 | Now (partly) |
| T13 | .NET and C++ disagree about a struct's layout and memory is corrupted | T E | sizes and offsets asserted at compile time; `tg_layout_info` compared at startup | P0, P1 | the ABI compile job; a deliberately wrong layout stops startup | Now (header), Planned (startup) |
| T14 | A memory or threading bug in the engine exposes or corrupts data | T I D | ownership rules in the ABI, ASan, UBSan, TSan, fuzzing, `graph` holds no secrets but its service and database credentials | P2 | sanitizer jobs; concurrent query and apply stress | Planned |
| T15 | A reorg, or a block becoming canonical again, leaves a wrong graph | T | visibility intervals, one atomic event per segment | C2 | forced reorgs: graph hash equals a fresh build | Planned (schema: Now) |
| T16 | Fabricated zero-value transfers create false links | S | zero-value edges excluded from paths, cycles and flow by default | P2 | fixtures F08 and later the engine | Planned (semantics fixed) |
| T17 | A token contract emits misleading `Transfer` events | S T | token allowlist, exact event shape | C1 | non-allowlisted and four-topic logs are ignored | Planned |
| T18 | A record is altered before it is sealed | T R | restricted database roles, triggers, short sealing interval | P5 | lag is measured and published | Planned (roles: Now) |
| T19 | A restore silently rewinds history | T R | new epoch and log ID, comparison with the off-host checkpoint before workers start | P7 | restore drill; an old watermark is refused | Planned |
| T20 | Huge amounts are used to escape amount rules | T | exact storage to 2^256-1; the engine flags what it cannot compute and rules report insufficient data | P4 | oversized amounts produce the flag, never zero | Planned (storage: Now) |

## Weakest today

- **T18.** Between a write and its sealing, a database superuser can change data without any cryptographic trace. This is accepted and stated, not solved.
- **T12.** Python packages are pinned by version and not by hash, operating system packages in the dev container are not pinned, and branch protection is not yet set.
- **T9.** Two providers can share a fault. Coverage is a claim about what was asked, not proof of what exists.

## Not covered

Denial of service at network level, a compromised host or hypervisor, malicious maintainers acting together, and physical access.
