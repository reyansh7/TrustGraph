# ADR 0014: Watchlist chain ingestion with recorded coverage

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption. Provider support (E10) is tested in Phase C1
- **Source:** Architecture §2, §11; Phase 0 plan X4, C7

## Context

Public Ethereum mainnet is read, never written, and no address is attributed to a person. Indexing the whole chain is not affordable.

## Decision

Fetch `Transfer` logs with `eth_getLogs` for watched senders and recipients, from allowlisted tokens only. Record which address and block ranges are covered. A gap means unknown, never "no transfers". A transfer is identified by `(chain_id, block_hash, log_index)`, and its ID is a UUIDv5 derived from it.

**Clarification C7:** the ledger rejects self-transfers. Chain data keeps them.

## Alternatives

| Alternative | Why not |
|---|---|
| Index the full chain | Storage and RPC cost |
| Third-party indexer | A dependency that controls completeness and provenance |
| Random IDs | Replaying would create duplicates |
| Transaction hash as identity | Several logs share one transaction |

## Consequences

- Affordable. Results cover the neighbourhood of watched addresses and must say so.
- Internal ETH transfers are out of scope.
- The ID name format can never change.

## Reverse this if

Investigations routinely need hops that wider watchlists cannot supply affordably.
