# ADR 0019: Contracts before implementation

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement
- **Source:** Phase 0 plan D1

## Context

Two people need to build against each other from the first day.

## Decision

Schemas, the C header and the database definition are written first. Each contract is a file plus a check that runs in CI.

## Alternatives

| Alternative | Why not |
|---|---|
| Code first | Faster start, but contracts drift |
| Documents only | Nothing enforces them |

## Consequences

- Some weeks with no running product.
- Some contracts will be revised in Phases 1 and 2.

## Reverse this if

Contracts change so often in Phases 1 and 2 that keeping them ahead of the code costs more than the mistakes they catch.
