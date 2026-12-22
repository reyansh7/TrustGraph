# ADR 0001: C++20 engine behind a C ABI

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis (E5, E6), tested in Phase 2
- **Source:** Architecture §4, §8, §9

## Context

The platform searches a relationship graph over time: neighbourhoods, time-respecting paths, cycles and flow patterns. A company would likely use PostgreSQL or an existing graph database at this size. The engine also exists to learn systems engineering and to give reproducible results.

## Decision

Write the graph engine in C++20 and call it from .NET through a C interface ([ADR 0024](0024-narrow-c-abi.md)). It holds an in-memory graph built from PostgreSQL, which stays authoritative ([ADR 0003](0003-postgresql-authoritative-event-log.md)).

## Alternatives

| Alternative | Why not |
|---|---|
| Recursive SQL | No new component, but bounded time-ordered path search is awkward to express. It is the baseline the engine is benchmarked against |
| Graph database | Another server to run, and it hides the data structures and algorithms |
| C++/CLI | Windows only |
| Separate C++ service | More network, less interop learning |

## Consequences

- Real memory-layout, concurrency and interop work.
- A native crash ends the process, so the engine runs apart from the public API.
- The engine has to justify itself in a benchmark, and the result is published either way.

## Reverse this if

The Phase 2 benchmark shows recursive SQL meeting the query targets on the 1M-edge dataset, with the engine not clearly faster.
