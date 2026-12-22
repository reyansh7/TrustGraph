# ADR 0029: Shortest paths are compared from their last edge backwards

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Verified on 2026-12-22: a label-dropping search matched exhaustive search on 300,000 random graphs (151,159 with a path), while the plan's smallest-ID tie-break differed on 2,934. The script was throwaway and is not in the repository. Phase 2 must repeat the test against the engine
- **Source:** Architecture §8; refines [ADR 0007](0007-visibility-intervals.md) and replaces the tie-break in the Phase 0 plan (M2)

## Context

The plan ranked shortest paths by fewest hops, then earliest arrival, then the smallest sequence of transfer IDs. It also let a search drop a label when another one at the same account arrives strictly earlier. The two disagree: the path with the smaller IDs can be the one that was dropped. An exhaustive search and a label-dropping search would then return different answers, and the differential tests would fail.

## Decision

After fewest hops, compare two paths from their last edge backwards, in edge order. See [graph semantics §6](../architecture/graph-semantics.md#6-shortest-path).

## Alternatives

| Alternative | Why not |
|---|---|
| Keep the ID tie-break and never drop labels | Path search becomes exponential on busy accounts |
| Keep the ID tie-break and keep labels that could win on IDs | Every label must remember its whole ID sequence, and dropping becomes rare |
| Leave ties unspecified | Two correct engines could return different paths, so results would not reproduce |

## Consequences

- Label dropping is safe, and "arrives earliest" falls out of the same rule.
- The preferred path among equals is no longer the one with the smallest IDs.

## Reverse this if

A case is found where dropping labels by this rule changes the answer compared with exhaustive search.
