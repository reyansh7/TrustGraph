# ADR 0026: A reference database definition with invariant tests

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. Tested against PostgreSQL from M5
- **Source:** Phase 0 plan D8

## Context

A written rule that was never broken on purpose is a guess.

## Decision

Plain SQL plus tests that try to break it, run against PostgreSQL 18. The Phase 2 EF Core migrations must pass the same tests.

## Alternatives

| Alternative | Why not |
|---|---|
| Wait for EF Core migrations | Rules are discovered late |
| Diagrams only | Nothing is executed |

## Consequences

- The schema exists twice until Phase 2. Once the migrations pass the same tests, the reference SQL is retired.

## Reverse this if

The reference SQL and the migrations keep diverging in ways the shared tests do not catch.
