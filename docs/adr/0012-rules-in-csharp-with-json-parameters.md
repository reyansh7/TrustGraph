# ADR 0012: Rules are C# with versioned JSON parameters

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §4, §10

## Context

An alert must be explainable, testable and reproducible.

## Decision

Rule logic is C#. Thresholds and weights are versioned JSON policies, activated through the `reference` stream. Each evaluation records the policy and algorithm versions. The score is an integer from 0 to 100 with a contribution per rule: a review priority, not a probability.

## Alternatives

| Alternative | Why not |
|---|---|
| A rule language | An interpreter to build and test |
| Machine learning first | Harder to explain, and there are no labelled outcomes from real investigations |

## Consequences

- Explainable and testable.
- Changing logic, as opposed to thresholds, needs a release.

## Reverse this if

Analysts need to change rule logic more often than releases ship.
