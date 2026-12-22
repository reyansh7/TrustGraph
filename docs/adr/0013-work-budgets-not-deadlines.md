# ADR 0013: Evaluation is bounded by work budgets, not time

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis (E9), tested in Phase 4
- **Source:** Architecture §1, §9, §10

## Context

With wall-clock deadlines, the same risk evaluation gave different results on different runs.

## Decision

Risk evaluation is limited only by counts of work done, and records when it was truncated. Interactive queries may also take a deadline and a cancel handle, and may return partial results marked truncated. A cancelled or timed-out evaluation stores nothing and is retried.

## Alternatives

| Alternative | Why not |
|---|---|
| Deadlines | The result depends on load and hardware |

## Consequences

- The same result on every run and architecture.
- A work budget does not bound latency exactly.

## Reverse this if

No budget can be found that keeps evaluations fast enough without frequent truncation.
