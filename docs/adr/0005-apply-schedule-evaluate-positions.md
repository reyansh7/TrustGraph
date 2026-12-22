# ADR 0005: Separate apply, schedule and evaluate positions

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis, tested in Phases 3 and 4
- **Source:** Architecture §1, §7

## Context

An earlier draft loaded tables at the newest version, so events between the last scheduled one and the newest never triggered evaluation. Alerts were lost.

## Decision

Three positions: `applied` (in memory, per instance), `scheduled` (durable, per stream) and `done_gen` (durable, per queue row). A queue row is permanent and holds `dirty_gen`, `done_gen` and the watermark it requires. A new lease holder evaluates nothing until `applied` covers `scheduled`.

## Alternatives

| Alternative | Why not |
|---|---|
| One checkpoint | Cannot say "applied but not yet evaluated" |
| Delete queue rows when done | Deleting resets the generation counter, so a late mark can be missed |

## Consequences

- Survives crashes and handover without lost alerts.
- More durable state, and a queue table that only grows.

## Reverse this if

Measurements show the queue table growing beyond the database budget, and a simpler scheme passes the same handover tests.
