# ADR 0004: Three streams, with state named by a watermark vector

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §4, §5; Phase 0 plan X1

## Context

The ledger API, the chain indexer and administrators produce changes independently. A result must name exactly the state it was computed from.

## Decision

Three streams, `ledger`, `chain:1` and `reference`, each with its own versions. A view is one version per stream. Events carry every ID the graph needs, so streams have no ordering dependency on each other. Anything that can change a result (policy activation, hub entry, address flag, coverage range) arrives as an event. Rules may not read mutable attributes from tables.

## Alternatives

| Alternative | Why not |
|---|---|
| One global stream | Independent producers would share one lock, and one bad event would halt everything |

## Consequences

- Every query and result carries a vector ([ADR 0007](0007-visibility-intervals.md)).
- One stream can halt and report stale while the others continue.

## Reverse this if

A required rule needs a guaranteed order between events on two different streams.
