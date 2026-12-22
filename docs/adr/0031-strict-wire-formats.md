# ADR 0031: One accepted form for each value, and a key on every POST

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. Format rules are checked by the fixture checker
- **Source:** Architecture §5, §13; refines [ADR 0003](0003-postgresql-authoritative-event-log.md) and [ADR 0008](0008-assets-and-amount-width.md)

## Context

The plan fixed amounts but left open which time strings are accepted, how a missing field enters a hash, and whether creating entities or relationships can be retried safely.

## Decision

- Times are UTC with a trailing `Z` and at most six fraction digits. Offsets and leap seconds are rejected.
- `content_hash` always contains `reversesTransferId`, as `null` when there is none.
- Every `POST` requires an `Idempotency-Key`, not only transfers.
- The stored response holds no stream version; `GET /receipts/{id}` reports it.

Details: [data representation](../architecture/data-representation.md).

## Alternatives

| Alternative | Why not |
|---|---|
| Accept any RFC 3339 offset and convert | Two texts for one instant, and more to get wrong in hashing |
| Keys only for transfers | A retried request could create a second entity or relationship |
| Put the version in the response | The key row is written before the version is assigned |

## Consequences

- Clients must send UTC and generate a key for every create.
- A client that needs the version makes one more request.

## Reverse this if

An integration cannot produce UTC timestamps or idempotency keys.
