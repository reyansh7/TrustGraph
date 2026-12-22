# ADR 0025: Fixtures are events plus expected answers

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. Fixtures are executed from Phase 2
- **Source:** Phase 0 plan D7

## Context

The schema, the C# reference graph and the engine must agree on the same truth.

## Decision

Each fixture is a JSON list of production-shaped events followed by queries with exact expected results. Structure is checked in Phase 0.

## Alternatives

| Alternative | Why not |
|---|---|
| Separate test cases in C++ and C# | They drift apart |
| Random tests only | No agreed correct answer |

## Consequences

- Working out answers by hand is slow, which is how the semantics get understood.

## Reverse this if

Once random comparison tests exist, keeping fixtures up to date costs more than the bugs they find.
