# ADR 0010: gRPC internally, with a rotatable service token

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Hypothesis (E2, E3), tested in Phase 1 and Phase 3
- **Source:** Architecture §4, §7, §13, §15

## Context

The public API calls the graph process over a private network.

## Decision

gRPC with a service token compared in constant time, accepting the current and previous token during rotation. Each call carries a deadline and a minimum watermark. The API resolves workers by DNS with round-robin and retries on `UNAVAILABLE`. TLS is added when calls cross hosts.

## Alternatives

| Alternative | Why not |
|---|---|
| HTTP with JSON | A typed contract and deadline propagation need extra tooling |
| Mutual TLS now | Certificate issue and rotation before there is a second host |

## Consequences

- Typed contracts and deadlines.
- Traffic is unencrypted inside the single host until TLS is added.

## Reverse this if

The Phase 1 experiments show cleartext gRPC on a second port or retry to another worker not behaving as expected.
