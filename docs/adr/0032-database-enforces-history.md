# ADR 0032: The database enforces history and reversal rules

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Verified against PostgreSQL 18.7: `contracts/sql` tests, each shown to fail with its rule removed
- **Source:** Architecture §5, §6; refines [ADR 0026](0026-reference-ddl-with-invariant-tests.md)

## Context

The planned schema left several guarantees to application code: stream versions have no gaps, closed history never changes, and a reversal mirrors its original. It also had no place for the watermark epoch, and required an event for every receipt, which an import with nothing accepted does not have.

## Decision

- Triggers enforce: a stream head moves by exactly one and each value has an event at commit; an event takes the current head; the only change to an interval is closing it; a reversal targets an ordinary ledger transfer and mirrors it.
- An exclusion constraint stops intervals overlapping (`btree_gist`, shipped with PostgreSQL).
- `platform_state` holds the epoch.
- A receipt has no event only when it belongs to an import. A receipt that names an event is checked, at commit, to have it.
- Only successful responses are stored under an idempotency key.

## Alternatives

| Alternative | Why not |
|---|---|
| Application checks only | One wrong code path, script or manual fix silently corrupts history |
| Stored procedures for the whole write path | The logic belongs in .NET; only the invariants belong here |
| A database sequence for stream versions | A rolled-back transaction leaves a gap |

## Consequences

- A faulty writer gets an error instead of damaging history.
- Each rule is enforced twice and must be changed in both places.
- Writers to one stream already take turns on its head; the triggers add a small cost inside that turn. Phase 3 measures it (E8).

## Reverse this if

The Phase 3 load test shows the triggers prevent the ingestion target.
