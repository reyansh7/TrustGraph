# ADR 0016: Signing keys live only in the integrity process

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Assumption
- **Source:** Architecture §3, §12

## Context

`api` faces untrusted users and `chain` parses untrusted RPC data.

## Decision

Checkpoint and anchor private keys are mounted only into `integrity`. Public keys are kept with their validity periods, and a new key is endorsed by the old one. Once a key is known to be compromised, a checkpoint signed with it is trusted only if an anchor shows that it existed before the compromise, because whoever holds the key could sign backdated ones.

## Alternatives

| Alternative | Why not |
|---|---|
| Keys in `api` or `chain` | A flaw in input handling could sign whatever an attacker likes |

## Consequences

- One more process to run.

## Reverse this if

Deployment gains a managed key service or hardware module, so that no process holds private keys.
