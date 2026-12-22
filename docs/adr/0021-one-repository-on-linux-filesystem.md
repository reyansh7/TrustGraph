# ADR 0021: One repository, on a Linux filesystem

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** In use since M0
- **Source:** Phase 0 plan D3

## Context

Contracts, engine and backend change together.

## Decision

One repository. On Windows it lives inside WSL, at `~/dev/TrustGraph`, not under `/mnt/c`. A file-sync client must not sync a Git directory.

## Alternatives

| Alternative | Why not |
|---|---|
| A folder on the Windows drive | Easier from Windows, much slower builds |
| Several repositories | Independent releases, but painful contract changes |

## Consequences

- One reviewed change can update a contract and both sides.
- Files are reached from Windows through `\\wsl.localhost`. Work is only backed up once pushed.

## Reverse this if

A component needs its own release cycle and owners.
