# ADR 0027: Hand-written OpenAPI and protobuf

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. The comparison test starts in Phase 1
- **Source:** Phase 0 plan D9

## Context

Clients and reviewers need a contract that changes only on purpose.

## Decision

The OpenAPI and protobuf files are the source. From Phase 1 a test compares the document ASP.NET generates with the file.

## Alternatives

| Alternative | Why not |
|---|---|
| Generate OpenAPI from code | Less typing, but the API becomes whatever was coded |

## Consequences

- Kept up to date by hand.

## Reverse this if

The comparison mostly fails on cosmetic differences. Then generate from code and review a committed snapshot.
