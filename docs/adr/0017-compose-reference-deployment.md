# ADR 0017: Docker Compose is the reference deployment

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption. Rolling the graph worker (E4) is tested in Phase 3; memory fit in Phase 7
- **Source:** Architecture §16

## Context

The platform must run on any container host.

## Decision

Compose with a proxy, a one-shot migration container, `api`, `graph`, `integrity`, PostgreSQL and Keycloak, plus optional `chain` and observability profiles. Memory limits, restart policies, private networks and file secrets. One host and no high availability, stated plainly.

## Alternatives

| Alternative | Why not |
|---|---|
| Kubernetes | A cluster to operate before any load needs it |

## Consequences

- Anyone can deploy it on one machine.
- Losing the host means restoring from backup. Upgrading `api` causes seconds of downtime.

## Reverse this if

An availability requirement appears that one host cannot meet.
