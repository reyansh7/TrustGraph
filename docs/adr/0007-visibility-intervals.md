# ADR 0007: Visibility intervals and as-of queries

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis, tested in Phase 2
- **Source:** Architecture §5, §8; Phase 0 plan X1, X2, C1, C5, C6, C8

## Context

Reversals and chain reorganisations change history, yet a past result must be reproducible. A single added/removed pair cannot express "orphaned, then canonical again".

## Decision

Each edge carries intervals `[from, to)` in its stream's versions, at most one open. A query names one version per stream.

- **Sort order:** `(occurred_at, order key, external ID)`. The chain order key is `(block_number, transaction_index, log_index)`, and zero off-chain.
- **A path may continue** on the same chain only with a strictly later order key, otherwise only with a strictly later `occurred_at`.
- **Reversal:** the original and the reversal are linked. From that version both are left out of flow, path and cycle rules, and both stay visible as evidence.
- **Clarification C1:** "ties by external ID" means the transfer's 16-byte ID, not the source's text identifier.
- **Clarification C5:** intervals are half-open, and a view must name every stream the engine holds.
- **Clarification C6:** every query excludes zero-value and reversed edges unless asked.
- **Clarification C8 (time):** timestamps finer than a microsecond are rejected.

## Alternatives

| Alternative | Why not |
|---|---|
| Change in place and rebuild | Past results cannot be reproduced |
| Copy a snapshot per version | Far more memory |
| Order by timestamp only | A whole block shares one timestamp |
| Order by arrival at the indexer | Money cannot move before it arrives |

## Consequences

- Past results are reproducible.
- More memory, and a version check on every edge.
- Equal off-chain times never form a path, so some real paths are missed.

## Reverse this if

Phase 2 shows interval checks putting the query targets or the memory budget out of reach.
