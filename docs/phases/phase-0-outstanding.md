# Phase 0: outstanding acceptance requirements

Phase 0 is **not complete**. Tracked here while Phase 1 runs. Last checked 22 December 2026. This replaces section 6 of the [report](phase-0-report.md), which was written before anything was committed.

## State of the repository

- Pull request 1 merged `d82c529` (M1) into `main`. Commit `126d746` (M2 to M8) is pushed to `reyansh/m1-architecture-decision-records` but **is not on `main`**.
- CI runs on pull requests and pushes to `main`, so **the `contracts`, `proto`, `abi` and `sql` jobs have never run on GitHub**. The last run on `main` passed `secrets`, `workflows` and `toolchain` on amd64 and arm64 only.
- The Phase 1 branch starts from `126d746`.

## Open items

| # | Criterion | Evidence today | Next step | Who |
|---|---|---|---|---|
| 1 | M2 to M8 merged to `main` | not on `main` | Open and merge a second pull request. Use a merge commit: a squash would make the Phase 1 branch conflict | you |
| 2 | All CI jobs pass on `main`, amd64 and arm64 | only the M1 jobs have run | Follows from item 1 | you |
| 3 | Each check seen to fail once on GitHub | seen locally only | One deliberately broken pull request | you |
| 4 | `main` protected, CI jobs required | public API: not protected, no rules | Repository settings | you |
| 5 | A clean clone passes on both machines | one machine only, before the commit | Each developer clones and runs the checks | both |
| 6 | Decision records approved by both | one approval on records 0001 to 0034 | Second developer reviews | both |
| 7 | Threat model reviewed | not reviewed | Second developer reviews | both |
| 8 | Contracts read by a second person | not done | Second developer reviews | both |
| 9 | Planted-error exercise, shared-understanding check, hours | [notes file](phase-0-notes.md) is blank | Do and record | both |
| 10 | Second username in `CODEOWNERS` | one name | Add once your teammate is a collaborator | you |
| 11 | Tag `phase-0` | no tags | After items 1 to 9 | you |

## Open decision

Records [0035](../adr/0035-phase-1-baseline-changes.md) (Phase 1 changes) and [0036](../adr/0036-proprietary-licence.md) (licence) also need the second developer's approval. The licence needs that developer's **written** consent before it is committed, and the two need a short written agreement on ownership. Until the licence change is merged, `main` on GitHub still offers the project under Apache-2.0, and no Phase 1 code should be pushed before the licence commit.

Phase 1 added a check for OpenAPI and event schemas (`tools/contracts/check_compatibility.py`, no new dependency). It is not on `main` yet.
