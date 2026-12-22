# ADR 0006: Leases with fencing tokens in PostgreSQL

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** PostgreSQL locking and clock behaviour verified in its documentation. The protocol is a hypothesis, tested in Phase 3
- **Source:** Architecture §7

## Context

Only one instance may write derived results. A paused former holder must not write after another has taken over.

## Decision

A `leases` row holds name, owner, fencing token and expiry. Each protected transaction, under `READ COMMITTED`, locks that row with `SELECT ... FOR UPDATE`, then checks the token and `expires_at > clock_timestamp()`. `now()` is unusable because it is fixed at transaction start. Statement, idle-in-transaction and transaction timeouts end a paused holder's session. Takeover increments the token. Lock order everywhere: lease, then `audit_head`, then stream head.

## Alternatives

| Alternative | Why not |
|---|---|
| Advisory locks | Ownership follows a connection and gives no token to check a later write against |
| External coordinator | New infrastructure, and the database would still have to reject stale writers |

## Consequences

- No new infrastructure.
- Safety depends on every protected write doing the check.

## Reverse this if

The paused-holder or lost-database tests (H3, H4) fail in a way timeouts cannot fix, or workers must write to something other than PostgreSQL.
