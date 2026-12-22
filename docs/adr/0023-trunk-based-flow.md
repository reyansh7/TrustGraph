# ADR 0023: Short-lived branches off main

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. Branch protection is intended and not yet confirmed as set up
- **Source:** Phase 0 plan D5

## Context

Small reviews are how each developer learns the other's half.

## Decision

Short-lived branches, merged into `main` through a pull request with one review and squash merge. The developers choose branch names, commit messages and when to merge. Conventional Commits are suggested. `main` is to be protected with required checks and no force push. A required approval starts once a second developer joins, because authors cannot approve their own pull requests.

## Alternatives

| Alternative | Why not |
|---|---|
| Git Flow | Release branches that are not needed yet |
| Commit straight to `main` | No review |

## Consequences

- Waiting for review. Agree to answer within 24 hours.
- The first commit went directly to `main`, because the repository was empty.

## Reverse this if

Review waits regularly exceed the agreed time and block work, or releases need long-lived maintenance branches.
