# Engine ABI 1.0: behaviour

The C interface between the .NET backend and the C++ engine. [`tg.h`](../../engine/include/trustgraph/tg.h) fixes the types and layout; this file fixes what the functions do. What queries mean is in [graph semantics](../../docs/architecture/graph-semantics.md).

Records: [0024](../../docs/adr/0024-narrow-c-abi.md), [0033](../../docs/adr/0033-abi-completion.md). Phase 1 implements five functions (version, layout, create, destroy, statistics); Phase 2 the rest ([0035](../../docs/adr/0035-phase-1-baseline-changes.md)).

## 1. Layout and versions

- Fixed-width types only. No `bool`, `enum`, `size_t` or bitfields cross the boundary. Little-endian.
- IDs are 16 bytes in RFC 9562 order.
- Padding is explicit (`reserved0`) and must be zero on input.
- Parameter and output structs begin with `struct_size` and `struct_version`. ABI 1.0 knows version 1 only, with `struct_size` equal to the size in the header. Another version is `TG_VERSION_MISMATCH`; a wrong size is `TG_INVALID_ARGUMENT`.
- Array elements carry no size. They are checked once, at startup, with `tg_layout_info`.
- `tg_abi_version` returns `(major << 16) | minor`. A caller requires its own major version and a minor version no older than its own. A minor version only adds.
- A library that does not yet export every function reports `TG_ABI_PARTIAL` (0.1) instead. A caller of a partial library requires exactly that version.

`tg_layout_info` writes 125 `uint32` values: for each of the 18 structs in the order the header asserts sizes (`tg_id` first, `tg_stats` last), its size, then its member offsets in the order the header asserts them. `tg_id` contributes its size only. `*count` is always set; a `capacity` below it gives `TG_BUFFER_TOO_SMALL` and writes nothing else.

## 2. Errors

| Status | Meaning |
|---|---|
| `TG_OK` | success, possibly truncated |
| `TG_INVALID_ARGUMENT` | a bad pointer, value or combination; nothing changed |
| `TG_VERSION_MISMATCH` | unknown `struct_version` |
| `TG_VIEW_NOT_APPLIED` | the view names a version the graph has not applied |
| `TG_OUT_OF_MEMORY` | allocation failed; nothing changed |
| `TG_LIMIT_EXCEEDED` | a graph capacity in `tg_graph_options` would be passed; nothing changed |
| `TG_CANCELLED` | the query was cancelled; there is no result |
| `TG_BUFFER_TOO_SMALL` | the output buffer cannot hold everything; nothing copied |
| `TG_POISONED` | an earlier unexpected failure left the graph unusable; destroy and rebuild |
| `TG_INTERNAL` | a bug |

No exception crosses the boundary. `error` may be null. Otherwise the caller sets its `struct_size` and `struct_version`, and on failure the engine writes the status and a NUL-terminated UTF-8 message. Messages are for logs and carry no amounts. On any failure `*out` is null.

## 3. Ownership and threads

| Handle | Created by | Freed by | Threads |
|---|---|---|---|
| `tg_graph` | `tg_graph_create` | `tg_graph_destroy` | queries run together; load and apply are exclusive |
| `tg_result` | a query | `tg_result_destroy` | immutable; any thread |
| `tg_cancel` | `tg_cancel_create` | `tg_cancel_destroy` | `tg_cancel_request` from any thread |

- The engine copies its inputs and keeps no pointer to them. There are no callbacks.
- A result is independent of the graph: later batches do not change it, and it may outlive the graph.
- Destroying null does nothing. Destroying a graph or cancel handle while a call is using it is a caller bug; .NET `SafeHandle` reference counting prevents it.
- A copy function needs `capacity` at least the count in `tg_result_info`.

## 4. Streams and batches

Stream codes: `ledger` 1, `reference` 2, `chain:1` 3. `reference` never reaches the engine: a batch or load mark for it is `TG_INVALID_ARGUMENT`.

A stream is **held** once the graph has applied a version above 0 of it, by load or by batch. A load mark with version 0 is accepted and ignored, so loading stream heads at 0 gives the same graph as replaying nothing.

**`tg_graph_load`** works on an empty graph only. Each edge has at least one interval; each interval names a loaded edge, has `1 <= from_version <= mark` and either `from_version < to_version <= mark` or `to_version = TG_OPEN`; intervals of one transfer do not overlap, and at most one is open.

**`tg_graph_apply_batch`** takes exactly the next version of one stream. It is atomic. It may be empty: a ledger event that changes no edge still advances the version.

| Rule | Detail |
|---|---|
| Adding a known transfer | every field identical, and no open interval |
| Retracting | the transfer has an open interval on this stream |
| One batch | no transfer ID twice in `edges`, twice in `retracted`, or in both |
| Ledger edges | `chain_id`, block number and both indexes are 0 |
| `chain:1` edges | `chain_id` is 1; `reversals` is empty |
| Input `flags` | only `TG_EDGE_AMOUNT_OUT_OF_RANGE`, and then `lo = hi = 0` |
| A reversal | its `reversal_id` is added in this batch; `original_id` is a known ledger transfer that is neither reversed nor itself a reversal |

The engine does not check that a reversal mirrors its original; the application does.

Capacities in `tg_graph_options` are each above 0; `max_edges` and `max_accounts` are at most 2^32-2.

## 5. Views, filters and limits

**View.** Each stream at most once. A stream may be named at version 0, held or not, and then shows nothing. Every held stream must be named, checked first (`TG_INVALID_ARGUMENT`); then a version above the applied one is `TG_VIEW_NOT_APPLIED`. A query never answers from an older state.

**Filter.**

| Field | Rule |
|---|---|
| `flags` | only the five `TG_FILTER_*` bits |
| `asset_id` | read with `BY_ASSET`; otherwise zero |
| `from_us`, `to_us` | read with `BY_TIME`, `from_us <= to_us`; otherwise both zero |
| `direction` | `TG_DIR_*` for neighbourhood; 0 for every other query |
| `hubs` | may be null when `hub_count` is 0 |

**Limits.** A query reads the limits marked below, and each must be above 0. It ignores the others.

| Query | `max_hops` | `max_nodes` | `max_edges` | `max_paths` | `work_budget` |
|---|---|---|---|---|---|
| neighbourhood | 1-6 | yes, at least the number of seeds | yes | | yes |
| paths | 1-6 | | | | yes |
| cycles | | | | yes | yes |
| components | | yes | | | yes |

`timeout_us` 0 means no timeout; negative is invalid. Cycle length comes from `tg_cycle_params.max_length`, 2 to 6.

## 6. Results

| Query | Nodes | Edges | Paths |
|---|---|---|---|
| neighbourhood | by `(depth, ID)` | in edge order | none |
| paths | the accounts along the path, `depth` = position | the path's edges, in edge order | 0 or 1; steps give the path order |
| cycles | accounts in any cycle, by ID | edges in any cycle, in edge order | one per cycle, first edge first |
| components | by `(component, ID)` | none | none |
| export | none | by ID | none; intervals by `(ID, stream, from)`, reversals by original ID |

- `TG_EDGE_IS_REVERSAL` marks a reversal edge; `TG_EDGE_REVERSED_IN_VIEW` marks an original whose reversal is visible in the view.
- `truncated` is 1 exactly when `limits_hit` is not 0. A limit, budget or timeout returns `TG_OK`.
- A path or components query cut by the budget or timeout returns nothing but the flags.
- Export contains the intervals with `from_version` at or below the view, their edges, and the reversals whose reversal edge qualifies. An interval closed after the view is written as `TG_OPEN`.

## 7. Graph hash

Two graphs that answer every query alike at a view have the same hash. It is computed in .NET from `tg_query_export`: SHA-256 over, in order,

1. the 8 ASCII bytes `TGGRAPH1`;
2. `uint32` number of marks, then each mark with a version above 0 as a 16-byte `tg_watermark`, by stream code;
3. `uint64` number of edges, then each 120-byte `tg_edge` by ID, with `TG_EDGE_REVERSED_IN_VIEW` cleared;
4. `uint64` number of intervals, then each 40-byte `tg_interval`;
5. `uint64` number of reversals, then each 32-byte `tg_reversal`.

All integers are little-endian and all padding is zero. The `graphHash` vector in [`hashes.json`](../vectors/hashes.json) gives the bytes and digest for fixture F07 at version 2.

## 8. Checking the header

```bash
bash engine/tests/abi_check/compile.sh            # gcc, g++, clang, clang++
```

It compiles the header as C11 and C++20 with `-Werror -Wpadded`. The header's own assertions pin every size and offset.
