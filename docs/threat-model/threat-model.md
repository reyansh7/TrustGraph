# Threat model

Updated for Phase 1. Each phase updates it. The checklist is OWASP ASVS 5.0 Level 2, with no claim of certification.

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
| T1 | A stolen session or a cross-site request acts as a user | S E | `__Host-` HttpOnly cookie, server-side sessions with timeouts and revocation, antiforgery token, Origin check | P1 | unsafe request without token or from another origin is refused; revoked session fails | Now; revoking a role before the session ends is P5 |
| T2 | A machine client replays or floods ingestion | T D | idempotency keys per client, unique external IDs, size, batch and rate limits | P2 | concurrent duplicates make one record; over-limit requests get `429` or `413` | Planned; idempotency keys per principal and a rate limit: Now |
| T3 | An investigator changes another's case | E R | object-level authorization, row version, audit entry per change | P5 | role matrix, including another investigator's case | Planned |
| T4 | Crafted input crashes or corrupts the engine | T D | validation before SQL and engine, fixed-width ABI, all exceptions caught, separate process | P2 | fuzzing and sanitizers on batch and query entry points | Planned (ABI layout: Now) |
| T5 | One query exhausts memory or CPU | D | hop, node, edge and work limits, deadlines, cancellation, bounded concurrency | P2 | worst-case hub query stays within its budget and is marked truncated | Planned |
| T6 | A stale worker writes after losing its lease | T | fencing token checked under a row lock with `clock_timestamp()`, transaction timeouts | P3 | pause a holder past expiry: its write is refused and takeover proceeds | Planned |
| T7 | A database user edits or truncates audit rows | T R | hash chain, Merkle log, signed checkpoints held off host, verifier with a key pinned out of band | P5 | edit, delete, insert and truncate are each reported | Planned |
| T8 | A signing key leaks | S T | key only in `integrity`, rotation endorsed by the old key; after compromise, only checkpoints with independent proof of age are trusted ([0034](../adr/0034-proof-of-age-before-anchors.md)) | P5 | a backdated checkpoint signed with the leaked key is rejected | Planned |
| T9 | The RPC provider lies or omits logs | T D | chain ID check, block-hash fetching, header checks, second-provider reconciliation, coverage ranges, halt on conflicting finality | C1 | recorded faulty responses; a gap shows as unknown, never as no transfers | Planned |
| T10 | A token name injects script or a spreadsheet formula | T E | output encoding, CSV formula escaping, names never used as identifiers | P6 | hostile names render as text and export inert | Planned |
| T11 | A secret is committed to the public repository | I | `.gitignore`, gitleaks over full history in CI | P0 | a canary value fails the `secrets` job | Now |
| T12 | A malicious dependency or action runs in CI or ships | T E | actions pinned by commit, base images by digest, downloaded tools by checksum, Python packages by version, read-only CI token, approval for new dependencies | P0, P7 | review of every dependency change; scans and SBOM from P7 | Now (partly): NuGet audit fails the build, images are scanned |
| T13 | .NET and C++ disagree about a struct's layout and memory is corrupted | T E | sizes and offsets asserted at compile time; `tg_layout_info` compared at startup | P0, P1 | the ABI compile job; a deliberately wrong layout stops startup | Now |
| T14 | A memory or threading bug in the engine exposes or corrupts data | T I D | ownership rules in the ABI, ASan, UBSan, TSan, fuzzing, `graph` holds no secrets but its service and database credentials | P2 | sanitizer jobs; concurrent query and apply stress | Planned (ASan, UBSan: Now) |
| T15 | A reorg, or a block becoming canonical again, leaves a wrong graph | T | visibility intervals, one atomic event per segment | C2 | forced reorgs: graph hash equals a fresh build | Planned (schema: Now) |
| T16 | Fabricated zero-value transfers create false links | S | zero-value edges excluded from paths, cycles and flow by default | P2 | fixtures F08 and later the engine | Planned (semantics fixed) |
| T17 | A token contract emits misleading `Transfer` events | S T | token allowlist, exact event shape | C1 | non-allowlisted and four-topic logs are ignored | Planned |
| T18 | A record is altered before it is sealed | T R | restricted database roles, triggers, short sealing interval | P5 | lag is measured and published | Planned (roles: Now) |
| T19 | A restore silently rewinds history | T R | new epoch and log ID, comparison with the off-host checkpoint before workers start | P7 | restore drill; an old watermark is refused | Planned |
| T20 | Huge amounts are used to escape amount rules | T | exact storage to 2^256-1; the engine flags what it cannot compute and rules report insufficient data | P4 | oversized amounts produce the flag, never zero | Planned (storage: Now) |
| T21 | A copy of the database is used to take over sessions | S I | only a hash of each session key is stored; tickets and keys are encrypted under a certificate kept outside the database | P1 | no cookie or readable ticket in the database; without the certificate no session opens | Now |
| T22 | A caller forges its address to escape the rate limit | S D | `X-Forwarded-For` is read only from the proxy's network | P1 | a header from elsewhere changes nothing | Now |
| T23 | The ID token in the sign-out address is read from history or a log and used | S I | it is not accepted as a bearer token; it names a session that sign-out has already ended | P1 | the API answers 401 to it | Now |
| T24 | Traffic between services is read or altered | T I | private Compose network, service token on gRPC, a password per database login, only the services may connect to the database; **no encryption** between services, including the fetch of token-signing keys from Keycloak | P7 | a call without the token is refused | Planned (token: Now) |
| T25 | Generated secrets are read from disk or copied into an image | I | directory mode 0700, ignored by git and by image builds, mounted as files and never as values in the Compose file | P1 | the secret scan of the tree; image scan for secrets | Now |
| T26 | The test-only worker with failing native code is deployed | D T | a separate build target and Compose file; no job publishes images | P8 | the release job publishes `api`, `graph` and `migrate` only | Planned |
| T27 | A sign-in is hijacked: intercepted code, forged callback, redirect to another site | S | PKCE, state and nonce, pushed authorisation requests, return paths on this site only | P1 | forged callback and outside return address are refused | Now |
| T28 | A vulnerability in the proxy, the one process facing callers, is published and nobody patches our build | E D | module versions and content pinned in `deploy/compose/caddy/`; Trivy and govulncheck fail CI; non-root, no capabilities, no shell or packages in the image | P1, P8 | the scan fails on the official image of 23 December 2026 and passes on ours | Now, for what a run of CI sees. Scheduled scans are deferred (23 December 2026) |

## Weakest today

- **T18.** Between a write and its sealing, a database superuser can change data without any cryptographic trace. This is accepted and stated, not solved.
- **T12.** Python packages are pinned by version and not by hash, operating system packages in the dev container are not pinned, and branch protection is not yet set. The proxy is our own build, with module versions above the set Caddy tests with (T28). The `postgres` and `keycloak` images have known high findings.
- **T24.** A process that joins the internal network can read gRPC and database traffic, and one that can alter it could replace the keys tokens are checked with. Accepted for one host; TLS is needed before crossing hosts.
- **T1.** A role taken away at the identity provider lasts in a browser until the session ends, at most 8 hours.
- **T9.** Two providers can share a fault. Coverage is a claim about what was asked, not proof of what exists.

## Blocking public deployment

**This system must not be reachable from a public network yet.** The Compose stack publishes on `127.0.0.1` only. No script or pipeline deploys it, so this block is a rule, not a mechanism.

Unfiltered scan of the upstream images, 23 December 2026:

| Image | Part | High | Critical | With a fix |
|---|---|---|---|---|
| `postgres:18` | Debian packages | 81 | 1 | none |
| `postgres:18` | `gosu` (includes CVE-2025-68121) | 29 | 1 | all |
| `keycloak:26.8` | Red Hat packages | 7 | 0 | none |

A count is findings, one per affected package, not distinct CVEs: the Debian row is 26 CVEs and the Keycloak row 2. None has been checked for reachability. The `api`, `graph`, `migrate` and `caddy` images have no high or critical finding, with or without a fix.

A second limit to settle first: the request limit for callers is by address, and behind Docker's published ports or a NAT many callers can share one, so one of them could use it up for all. This has not been measured.

To lift the block, each finding is fixed by a newer image, removed by building that image differently, or assessed and accepted in writing by both developers. The other limits also apply: no TLS between services (T24) and certificates from a local authority only. Nothing scans on a schedule, so scan the images again when lifting the block is considered.

## Not covered

Denial of service at network level, a compromised host or hypervisor, malicious maintainers acting together, and physical access.
