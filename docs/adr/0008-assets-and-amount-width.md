# ADR 0008: Asset registry, 256-bit amounts stored and 128-bit in the engine

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** ERC-20 amounts verified as uint256. The .NET mapping (E1) is tested in Phase 1
- **Source:** Architecture §5; Phase 0 plan X3

## Context

Token amounts are `uint256` and fiat amounts are whole minor units. Money must never be rounded.

## Decision

An `assets` table holds each asset and its decimals, fixed once used. On the wire an amount is a string matching `^(0|[1-9][0-9]{0,77})$`. It is stored as `NUMERIC(78,0)`, at most 2^256-1, and read as `BigInteger` explicitly, because Npgsql reads `numeric` as `decimal` by default. The engine holds two `uint64` values. A larger amount keeps its edge, flagged `AMOUNT_OUT_OF_RANGE`, and amount rules report insufficient data. No floating point, no cross-asset sums, no currency conversion.

## Alternatives

| Alternative | Why not |
|---|---|
| 64-bit integer | Loses data: at 18 decimals it holds only about 9.2 tokens |
| 256-bit arithmetic in the engine | Cost and code for values that almost never occur |
| Floating point | Rounds |

## Consequences

- Oversized values are flagged, not lost.
- `NUMERIC(78,0)` silently rounds fractions, so input must be validated before SQL.

## Reverse this if

Oversized amounts in allowlisted assets are common enough that amount rules often report insufficient data.
