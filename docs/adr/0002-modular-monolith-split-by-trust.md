# ADR 0002: .NET modular monolith, roles split by trust

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §3, §4

## Context

Two developers build the system. Untrusted users, native code and signing keys carry different risks.

## Decision

One .NET 10 codebase in modules, run as a few processes: `api` (public), `graph` (native code), `integrity` (signing keys) and, in V1.1, `chain` (untrusted RPC data). Untrusted input never shares a process with signing keys.

## Alternatives

| Alternative | Why not |
|---|---|
| Microservices | Many deployables and network contracts for two people |
| One process | A native crash would take the API down, and signing keys would share memory with untrusted input |

## Consequences

- Few deployables with clear boundaries.
- PostgreSQL is where the processes meet.
- Module boundaries must be enforced by project references, or they erode.

## Reverse this if

Releases of one role are repeatedly blocked by unfinished work in another, or load tests show a module that needs to scale in a way this split cannot.
