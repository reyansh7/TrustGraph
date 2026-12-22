# ADR 0030: Every event can be replayed on its own

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Judgement. Bootstrap against replay is tested in Phase 3
- **Source:** Architecture §5, §7; refines [ADR 0004](0004-streams-and-watermark-vector.md)

## Context

The architecture requires that loading tables and replaying events give the same graph and the same reference data. Two gaps in the plan's event list broke that:

- `RelationshipSuperseded` carried only two IDs, so replay could not know what the replacement said;
- some ledger events change no edge, so an engine that skipped them would fall behind its stream.

## Decision

- `RelationshipSuperseded` carries the replaced observation's ID and the whole replacement. One correction is one event.
- A version that changes no edge is still applied to the engine, as an empty batch.
- An import in which nothing is accepted writes no event and uses no version.

## Alternatives

| Alternative | Why not |
|---|---|
| Two events for a correction | A view between them would show both the old and the new observation |
| Read the replacement from its table during replay | Replay would depend on data outside the log |

## Consequences

- Replay needs only the log.
- Events are slightly larger.

## Reverse this if

Relationship content grows too large to repeat in an event.
