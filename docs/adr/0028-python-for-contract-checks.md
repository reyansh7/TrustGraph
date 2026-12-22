# ADR 0028: Python for contract checks

- **Status:** Accepted 2026-12-22; second developer's review pending
- **Evidence:** Tools installed in the dev container
- **Source:** Phase 0 plan D10

## Context

The checks are short and should not depend on either product stack.

## Decision

`jsonschema` and `openapi-spec-validator`, tested with the standard `unittest` module. `buf`, `gitleaks` and `actionlint` as binaries.

## Alternatives

| Alternative | Why not |
|---|---|
| A .NET test project | Belongs to Phase 1 |
| Node tools | A third runtime |

## Consequences

- One more language to read.

## Reverse this if

The Phase 1 .NET tests end up duplicating these checks.
