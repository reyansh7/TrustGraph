# ADR 0009: The C interface returns immutable result handles

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §1, §9

## Context

With caller-sized buffers, an expensive query ran twice (once for the size), possibly on two different versions. Thread-local error text can be lost or overwritten.

## Decision

A query returns a `tg_result` that the caller owns until it destroys it. The caller reads its sizes, then copies into its own buffers. Errors come back as a status code plus a caller-owned `tg_error` for that call. .NET holds results in `SafeHandle`s.

## Alternatives

| Alternative | Why not |
|---|---|
| Caller-sized buffers | Two executions, possibly inconsistent |
| Callbacks from native into managed code | Harder lifetimes and re-entrancy |
| Thread-local "last error" | Unreliable across threads |

## Consequences

- One execution per query.
- One more lifetime to manage. A leaked handle leaks native memory.

## Reverse this if

Profiling shows allocating and copying results to be a significant part of query latency.
