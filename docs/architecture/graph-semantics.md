# Graph semantics

What every query means. The C# reference graph and the C++ engine must both give these answers. If code and this document disagree, the code is wrong or this document needs a new decision record.

Records: [0007](../adr/0007-visibility-intervals.md), [0029](../adr/0029-path-tie-break.md). Byte-level rules: [data representation](data-representation.md). Interface: [ABI contract](../../contracts/abi/abi.md).

## 1. The graph

A directed multigraph. A vertex is an **account**. An edge is one **transfer**, identified by its 16-byte `transfer_id`. Two accounts may have any number of edges in either direction.

Each edge has: source, destination, asset, amount, `occurred_at` (microseconds, UTC), and, for chain transfers, `chain_id`, `block_number`, `transaction_index` and `log_index`. Off-chain transfers have all four chain fields equal to zero.

Only transfers are edges. Relationship observations are never traversed in this version of the interface.

## 2. Ordering

### 2.1 Edge order (for sorting)

Compare, in turn: `occurred_at`, `chain_id`, `block_number`, `transaction_index`, `log_index`, `transfer_id`. IDs compare as 16 unsigned bytes, first byte most significant. No two edges are equal, so every sort has one result.

### 2.2 May follow (for time)

Edge `b` **may follow** edge `a` when:

- both have the same non-zero `chain_id`, and `(block, transaction, log)` of `b` is strictly later than that of `a`; or
- otherwise, `b.occurred_at` is strictly later than `a.occurred_at`.

Sorting and following are different questions. Two off-chain transfers at the same instant have a sort order (by ID), but neither may follow the other: nothing says which money moved first.

### 2.3 Rules chain data must obey

Among the chain transfers visible in any one view, for one chain:

- transfers in the same block have the same block hash and the same `occurred_at`;
- a later block never has an earlier `occurred_at`.

Ingestion must guarantee this; the engine assumes it. With it, "may follow" is a strict order: never circular, and if `b` may follow `a` and `c` may follow `b`, then `c` may follow `a`. Path search depends on that.

## 3. Views

A **watermark** is one version per stream. The engine **holds** a stream once it has applied a version above 0. An edge is **visible** in view `W` when one of its intervals `[from, to)` satisfies `from <= W[stream] < to`. An open interval has no `to`.

- A view names every stream the engine holds, and no stream twice.
- Naming a stream at version 0 is valid and shows nothing from it, whether or not it is held. So a view recorded before a stream had data can still be answered later.
- Leaving out a held stream is an error (`INVALID_ARGUMENT`). This is checked first, so it is the answer even when another version is also unapplied.
- A version the engine has not applied yet is an error (`VIEW_NOT_APPLIED`), never an older answer.
- The `reference` stream does not reach the engine.

Any applied version can be queried, not only the latest. That is what makes results reproducible.

## 4. Reversals and filters

A reversal is a new transfer linked to the one it cancels. It **applies** in a view when the reversal edge is visible there. From then on:

- the original is **reversed**;
- both edges are left out of queries unless `INCLUDE_REVERSED` is set.

Both stay in the data, visible as evidence.

Only a **ledger** transfer can be reversed. A chain transfer is undone by a reorganisation, which closes its interval. A ledger reversal of it would tie the two streams' order together.

An edge has a **zero amount** when its amount is zero and it is not marked out of range. An **out-of-range** amount (2^128 or more) is carried as zero with a flag. It is never a zero amount.

The **default filter** removes zero-amount edges and reversed pairs. Zero-value chain transfers cost an attacker almost nothing and can be used to fabricate links. Optional filters narrow by asset and by time (`from` inclusive, `to` exclusive). Every filter applies to every query.

## 5. Neighbourhood

Input: one or more seed accounts, a direction (out, in, both) and a hop limit `k` from 1 to 6.

Seeds are deduplicated and always returned, at depth 0, even when unknown to the graph or without edges. A `max_nodes` below the number of seeds is `INVALID_ARGUMENT`. Work proceeds level by level:

1. Take the nodes at depth `d`, in ID order.
2. Skip a hub unless it is a seed or `EXPAND_HUBS` is set.
3. Take its filtered edges in the requested direction, in edge order.
4. For each edge not yet in the result, add it. A newly reached account gets depth `d + 1`.
5. Repeat for `d + 1` while `d < k`.

So an edge is included when it was traversed from a node with depth below `k`. Nodes are returned ordered by `(depth, ID)`, edges in edge order.

**Truncation.** Stop before the first edge that would exceed `max_edges`, or whose new account would exceed `max_nodes`. If that edge would exceed both, both are reported. Because the order of work is fixed, the same query on the same view always cuts in the same place.

## 6. Shortest path

Input: two different accounts, a mode (static or temporal) and a hop limit from 1 to 6. Paths follow edge direction. The same account twice is `INVALID_ARGUMENT`; an account the graph has never seen simply has no path.

Unless `EXPAND_HUBS` is set, a path does not pass **through** a hub. A hub may be the source or the target.

- **Static:** consecutive edges only need to connect.
- **Temporal:** each edge must also be allowed to follow the one before.

At most one path is returned, the first in this order:

1. fewest edges;
2. then compare the two paths **from their last edge backwards**, and take the one whose edge comes first in edge order at the first difference.

Rule 2 means "arrives earliest", and it decides earlier hops the same way. A path never repeats an account: removing a loop gives a shorter path that is still valid.

"No path" means none within the hop limit. An exhausted budget returns no path and `truncated`; a path that might not be the best one is never returned.

**Why backwards** ([record 0029](../adr/0029-path-tie-break.md)). A search keeps, for each account, only the labels that could still win. Suppose two edges reach `B`, and then one edge goes on to `C`:

```
A ──e1: 10:00, ID ...09──► B ──e3: 12:00──► C
A ──e2: 11:00, ID ...01──►┘
```

`e1` arrives earlier, so anything that may follow `e2` may also follow `e1`, and a search drops `e2`. A tie-break on "smallest sequence of IDs" would prefer `e2, e3`, which was just dropped. Comparing from the end agrees with what the search keeps: the answer is `e1, e3`.

**Which labels may be dropped.** At one account, a path `P` makes `Q` useless when `P` has no more edges than `Q`, and `P`'s last edge is strictly earlier: by `(block, transaction, log)` on the same chain, otherwise by `occurred_at`. In every other case keep both.

## 7. Cycles

Input: one account, a maximum length from 2 to 6, a time window and a tolerance.

A cycle is a closed path through the account that:

- has 2 to `max_length` edges and repeats no account;
- is temporal: each edge may follow the one before (nothing is required between the last and the first);
- uses one asset;
- satisfies `last.occurred_at - first.occurred_at <= window`;
- keeps each consecutive pair within the tolerance: `|next - previous| * 10000 <= tolerance_bps * previous`, computed in at least 192 bits.

An out-of-range amount never satisfies the tolerance. A tolerance of `TG_NO_TOLERANCE` turns the amount test off.

Because "may follow" is a strict order, a cycle has exactly one starting edge, its earliest. It is reported from there, even when that is not the queried account. Cycles are ordered by comparing their edges one by one from the first; `max_paths` keeps the first ones and marks the result truncated (`PATHS`) when it drops any. Unless `EXPAND_HUBS` is set, hubs other than the queried account are not passed through. An account the graph has never seen is in no cycle.

## 8. Components

Weak (direction ignored) or strong (direction respected) components of the filtered view. Time order is ignored.

Members are accounts with at least one filtered edge to **another** account. Components are numbered from 0 in order of their smallest member ID, and nodes are returned by `(component, ID)`. The hub list does not apply, with or without `EXPAND_HUBS`.

## 9. Self-transfers

An edge from an account to itself appears in neighbourhoods and exports. Paths, cycles and components ignore it.

## 10. Limits and determinism

- A parameter outside its stated range is `INVALID_ARGUMENT`.
- A limit, the work budget or a timeout being reached is not an error: the result is marked `truncated` and says which limit.
- A path or component query cut by the work budget or timeout returns nothing, because a partial answer would look like a true one. A component query over `max_nodes` keeps the first nodes in `(component, ID)` order.
- Cancellation returns no result.
- The work budget counts adjacency entries examined. Where it cuts is fixed for one algorithm version on every architecture, and may change between versions.
- A timeout depends on the machine, so risk evaluation never uses one.
- No result depends on insertion order or internal identifiers.

## 11. Worked examples

All on 2027-01-01 UTC. Each is a fixture in [`contracts/fixtures/graph`](../../contracts/fixtures/graph/).

| Fixture | Rule shown |
|---|---|
| F01 neighbourhood | depth and direction |
| F02 same block | one timestamp, ordered by transaction and log |
| F03 equal time | no temporal path between equal off-chain times |
| F04 cycle | window and tolerance are inclusive |
| F05 false cycle | a strong component that is not a temporal cycle |
| F06 reversal | before and after a reversal applies |
| F07 reorg and back | three views of one edge's history |
| F08 zero and self | the default filter and self-transfers |
| F09 large amounts | out of range is not zero |
| F10 path tie-break | the case above |
| F11 hubs and assets | hubs on paths and cycles, the asset filter, one asset per cycle |
| F12 versions without edges | imports, and versions that change no edge |
| F13 streams at version zero | a view recorded before a stream had data |
