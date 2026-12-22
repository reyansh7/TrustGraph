# ADR 0018: Readers ship before writers

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption. Rollback is tested in Phase 3 (H7)
- **Source:** Architecture §5; Phase 0 plan X6, C9

## Context

Old images must stop safely on data they do not understand, and rollback must still work.

## Decision

Events are never rewritten, and old versions are converted when read. Release N learns to read a new version; release N+1 writes it, behind a flag. First use records a minimum reader version, and an older image refuses to start below it. Readers reject unknown fields and versions, and an unknown one halts that stream. Database changes expand first and contract later.

**Clarification C9:** any change to an event payload raises `schemaVersion`.

## Alternatives

| Alternative | Why not |
|---|---|
| Rewrite old events | Destroys the record that integrity proofs cover |
| Tolerant readers | A silently ignored field would let two instances build different graphs |

## Consequences

- Safe rollback.
- Every new format takes two releases.

## Reverse this if

Upgrades become stop-everything operations with no rollback requirement.
