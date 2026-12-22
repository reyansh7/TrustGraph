# ADR 0003: PostgreSQL is authoritative, with a gapless event log

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis (E8), tested in Phase 3
- **Source:** Architecture §4, §6; Phase 0 plan X5, C8, C10

## Context

The graph is derived data. Every process must be able to rebuild it and to know that no event below version N is still on its way.

## Decision

All durable state lives in PostgreSQL. The event is written in the same transaction as the records it describes. A write transaction authorises, validates, records the idempotency key, inserts the records, locks the stream head, takes the next version (`UPDATE stream_heads ... RETURNING`), inserts the visibility intervals and the event, commits, then acknowledges.

- **Clarification C10:** this order corrects architecture §6, which listed intervals before the lock. That cannot work, because `from_version` is not yet known.
- **Clarification C8 (versions):** stream versions stop at 2^53-1, so they stay exact for JSON readers that use floating-point numbers.

Every change that affects the graph goes through this path. Direct SQL edits are not supported.

## Alternatives

| Alternative | Why not |
|---|---|
| Message broker | A second system to keep consistent with the database |
| Logical decoding | More moving parts to operate |
| Sequences or a transaction-ID watermark | They can leave gaps or commit out of order, so a reader cannot trust a position |

## Consequences

- Simple and correct.
- Writers to one stream queue behind each other. That is the throughput limit.

## Reverse this if

The Phase 3 load test cannot sustain 100 events/s with acknowledgement p95 of 300 ms, and lock waits on the stream head are the cause.
