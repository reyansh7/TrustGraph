# ADR 0024: A narrow C interface to the engine

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. The header is compiled and checked from M4
- **Source:** Architecture §9; Phase 0 plan D6, C2, C3, C4

## Context

.NET cannot safely call C++ classes, and data layout must not depend on the compiler.

## Decision

Plain C functions over fixed-width data, with opaque handles, explicit sizes and immutable results ([ADR 0009](0009-immutable-result-handles.md)). No callbacks. Little-endian only.

- **Clarification C2:** only parameter structs start with `struct_size`. Array elements are checked through `tg_layout_info`.
- **Clarification C3:** version 1.0 of the interface holds transfers only. Hub lists are query inputs. Flag, relationship and feature support arrive as minor versions.
- **Clarification C4:** `tg_graph_load` is added, because batches alone cannot restore historical intervals at startup.

## Alternatives

| Alternative | Why not |
|---|---|
| C++/CLI | Windows only |
| SWIG | Generated code hides the lesson |
| A separate C++ gRPC service | More network, less interop learning |

## Consequences

- Marshalling is written by hand.
- A new major version is needed for anything but additions.

## Reverse this if

Layout mistakes keep getting past the checks, or the engine must be isolated in its own process.
