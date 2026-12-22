# ADR 0034: Proof of age for checkpoints before anchors exist

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement
- **Source:** Architecture §12; adds to [ADR 0016](0016-signing-keys-only-in-integrity.md)

## Context

ADR 0016 trusts a checkpoint signed with a compromised key only if an anchor shows it existed before the compromise. Anchors arrive in V1.1. In V1 that leaves no way to trust any checkpoint signed with such a key. A timestamp inside the checkpoint proves nothing, because whoever holds the key writes it.

## Decision

Until anchors exist, a checkpoint signed with a compromised key is trusted only if both hold:

- an identical copy was already in an off-host store before the compromise, dated by that store;
- that store lets the `integrity` service add objects but not change or delete them.

Once anchors exist, ADR 0016 applies unchanged.

## Alternatives

| Alternative | Why not |
|---|---|
| Trust the signing time in the checkpoint | The attacker chooses it |
| An RFC 3161 timestamp authority | A new external dependency for a gap that V1.1 closes |
| Trust nothing signed by the key | Loses all V1 evidence after one leak |

## Consequences

- Phase 5 writes checkpoints to such a store, and Phase 7 verifies the store's settings.
- Without such a store, nothing signed by a compromised key is trusted.

## Reverse this if

Anchoring moves into V1.
