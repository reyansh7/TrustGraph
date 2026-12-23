# ADR 0036: Proprietary licence, public repository

- **Status:** Accepted 2026-12-22 by one developer; the second developer's written consent is pending
- **Evidence:** GitHub's Terms of Service and the CodeQL terms read on 22 December 2026
- **Source:** Developer instruction; replaces the licence chosen in [ADR 0022](0022-public-repository.md)

## Context

The repository was published under Apache-2.0, which lets anyone use, change and redistribute it. The work is meant to be shown as a portfolio, not given away.

## Decision

The repository stays public. The licence is a proprietary, all-rights-reserved [LICENSE](../../LICENSE): any use beyond what GitHub's Terms or the law allow needs prior written permission from the holders of the material. Each developer keeps the copyright in their own contributions.

## Alternatives

| Alternative | Why not |
|---|---|
| Keep Apache-2.0 | Permits the reuse that is not wanted |
| A source-available licence that allows non-commercial use or evaluation | Permits some use, and none is wanted |
| A private repository | Loses the portfolio, free branch protection and free arm64 runners ([ADR 0022](0022-public-repository.md)) |

## Consequences

- Versions already published under Apache-2.0 stay available under it, up to commit `126d746`.
- GitHub's Terms still let others read and fork the repository on GitHub, and let GitHub use its content.
- Each developer needs the other's permission to reuse the other's work, so the two need a short written agreement.
- CodeQL's terms allow use in CI only on code released under an open source licence, unless a paid GitHub licence covers it. CodeQL is therefore dropped from the CI list in architecture §3, and the assumption in §23 that a public repository keeps it free no longer holds. Compiler and .NET SDK analyzers are used instead until a replacement is approved.
- Contributions from anyone else need a written agreement first.

## Reverse this if

The developers want others to use the code, or need a tool that is free only for open source.
