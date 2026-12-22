# ADR 0033: Completing the engine interface

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** The header compiles as C and C++ with GCC and Clang. Behaviour is executed from Phase 2
- **Source:** Phase 0 plan M4; completes [ADR 0024](0024-narrow-c-abi.md)

## Context

Mapping every fixture field onto the planned header left values with no way to be expressed, and rules two implementations could read differently. No struct changes: the additions are constants and behaviour.

## Decision

- `TG_NO_TOLERANCE` switches the cycle amount test off.
- `TG_FILTER_BY_TIME` switches the time filter on. Without it a zeroed struct would mean "before 1970" and hide everything.
- Stream codes are named constants.
- Each query requires the limits that apply to it to be above 0. Nothing defaults to unlimited.
- A stream at version 0 is not held and is left out of the graph hash. A view may still name it at 0, and then shows nothing from it, so views recorded before a stream had data stay answerable.
- A path or components query cut by the work budget or timeout returns nothing.

## Alternatives

| Alternative | Why not |
|---|---|
| 0 means unlimited | A forgotten field would remove a safety limit |
| Sentinel times instead of a filter flag | Callers must remember to set both on every query |
| Return a partial path or component | A path that is not the best, or a component split in two, is a wrong answer that looks right |

## Consequences

- Callers set every limit explicitly.
- An interface change from here on needs a new minor version.

## Reverse this if

A caller needs a partial answer and can treat it as partial.
