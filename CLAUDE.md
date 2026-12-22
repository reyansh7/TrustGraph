# Trust Graph

Temporal relationship and risk platform: C++ graph engine behind a C ABI, .NET 10 backend, PostgreSQL, Ethereum ingestion. Phase 0 holds contracts only; there is no product code yet.

## Where things are

| Path | Holds |
|---|---|
| `docs/architecture/` | frozen baseline (`trust-graph-v1.2.md`), graph semantics, data representation, processing states |
| `docs/adr/` | decision records |
| `contracts/` | events, OpenAPI, protobuf, engine ABI, SQL, fixtures, hash vectors |
| `engine/include/trustgraph/tg.h` | the engine interface |
| `tools/contracts/` | contract checkers and their tests |

## Rules

- The baseline is frozen. A change needs a new decision record approved by both developers.
- Contracts first: change the contract and its test before the code that implements it.
- Write the failing test first. Never weaken a check to pass it.
- Money is a string of base units on the wire and is validated before SQL. No floating point.
- A missing or oversized amount is flagged, never shown as zero.
- New dependencies need approval.
- The developers make all branches, commits, pushes and pull requests. Commit messages carry no tool or co-author trailers.
- Do not start a phase before its plan is approved.

## Checks

See [README](README.md#checks). Run them in the dev container; the SQL tests run from the host.
