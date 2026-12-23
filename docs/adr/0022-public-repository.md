# ADR 0022: Public repository under Apache-2.0

- **Status:** Licence choice superseded by [ADR 0036](0036-proprietary-licence.md) on 2026-12-22; the repository stays public
- **Evidence:** Free branch protection on public repositories verified. ARM64 CI runs
- **Source:** Phase 0 plan D4

## Context

On a free plan, branch protection, ARM64 runners and code scanning are free for public repositories. The work can also be shown in a portfolio.

## Decision

A public GitHub repository under the Apache-2.0 licence, with synthetic data only and secret scanning from the first commit.

## Alternatives

| Alternative | Why not |
|---|---|
| Private repository | Needs a paid plan for branch protection, meters runner minutes and charges for code scanning |

## Consequences

- Mistakes are public, and a leaked secret is public immediately.

## Reverse this if

The project has to hold code or data that cannot be public.
