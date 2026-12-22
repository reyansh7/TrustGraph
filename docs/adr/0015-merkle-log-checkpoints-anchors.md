# ADR 0015: One Merkle log, signed checkpoints, then on-chain anchors

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** RFC 9162 hashing and proofs verified
- **Source:** Architecture §1, §12

## Context

An auditor needs evidence that records were not changed or removed. A separate tree per batch cannot prove that one state extends another.

## Decision

A hash chain over audit entries, plus one cumulative append-only Merkle tree over audit entries and domain events, hashed as in RFC 9162, with inclusion and consistency proofs. Checkpoints are signed with ECDSA P-256 and copied off the host. V1.1 anchors roots on-chain. After a database restore, a new recorded epoch starts.

## Alternatives

| Alternative | Why not |
|---|---|
| A tree per batch | No consistency proofs |
| An attestation service | Trust and availability depend on a third party |

## Consequences

- Changes after sealing are detectable.
- Tampering before sealing is not. Sealing lag is measured and published.

## Reverse this if

Sealing or proof generation cannot keep up with the ingestion target.
