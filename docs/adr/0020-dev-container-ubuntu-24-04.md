# ADR 0020: Dev container on Ubuntu 24.04

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Built and checked in CI on amd64 and ARM64
- **Source:** Phase 0 plan D2

## Context

Both machines need the same tools, and native libraries must load in the runtime image. A library built against a newer C library may not.

## Decision

`.devcontainer/` is built from the .NET 10 SDK `noble` image, pinned by digest, plus compilers. It runs as a non-root user and gets no Docker socket.

## Alternatives

| Alternative | Why not |
|---|---|
| Tools installed directly in WSL | Faster, but machines drift apart |
| Nix | Exact, but steep to learn |

## Consequences

- Needs Docker running and a few gigabytes of memory.
- Operating-system package versions are not pinned.

## Reverse this if

Docker failures on a developer's machine repeatedly block work.
