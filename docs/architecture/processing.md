# Processing states

How a committed write becomes a graph change and then an alert, without losing or repeating work. It follows architecture §7 and records [0005](../adr/0005-apply-schedule-evaluate-positions.md) and [0006](../adr/0006-leases-with-fencing-tokens.md). Phases 3 to 5 build it.

## Three positions

| Position | Kept | Advanced by | Means |
|---|---|---|---|
| `applied` | in memory, per `graph` instance | every instance | these events are in this graph |
| `scheduled` | `projection_checkpoints`, per stream | the lease holder | their effects are queued for evaluation |
| `done_gen` | `evaluation_queue`, per account and window | the lease holder | these evaluations are complete |

## Transactions

| Name | What it does in one commit |
|---|---|
| WRITE | records, intervals, stream head, event ([data representation §7](data-representation.md#7-idempotency-and-provenance)) |
| ACQUIRE | take a free or expired lease and add 1 to its token |
| RENEW | extend the expiry of a lease still held and not expired |
| RELEASE | set the expiry to now, keeping the row and its token |
| SCHEDULE | fenced: mark queue rows and advance `scheduled` |
| EVALUATE | fenced: write evaluations and alerts and set `done_gen` |
| CASE | an investigator's action, checked against the row version |
| DISPOSE | an operator's audited skip of a bad event, with the correcting interval changes |

**Fenced** means the transaction, under `READ COMMITTED`, first runs `SELECT ... FOR UPDATE` on the lease row, then requires `fencing_token = mine` and `expires_at > clock_timestamp()`. `now()` is frozen at the start of a transaction and cannot be used. Lock order everywhere: lease, then `audit_head`, then stream head.

## Lease

```mermaid
stateDiagram-v2
    [*] --> Free
    Free --> Held: a worker wants it [ACQUIRE, token + 1]
    Held --> Held: renewal timer [RENEW, same token]
    Held --> Free: SIGTERM [RELEASE]
    Held --> Expired: clock passes expires_at [no transaction]
    Expired --> Held: any worker takes it over [ACQUIRE, token + 1]
```

- The token never goes down, so a row is never deleted.
- An expired holder cannot renew. It acquires again and gets a new token.
- A paused holder could still hold the row lock. Statement, idle-in-transaction and transaction timeouts end its session, so takeover is not blocked.
- Correctness never depends on RELEASE. It only shortens the wait.

## Queue row

```mermaid
stateDiagram-v2
    [*] --> Dirty: first change to the account and window [SCHEDULE]
    Clean --> Dirty: a later change [SCHEDULE, dirty_gen + 1]
    Dirty --> Dirty: another change [SCHEDULE, dirty_gen + 1]
    Dirty --> Evaluating: evaluator reads dirty_gen and required_watermark [no write]
    Evaluating --> Clean: finished, no newer generation [EVALUATE]
    Evaluating --> Dirty: finished, a newer generation arrived [EVALUATE]
    Evaluating --> Dirty: crash, lost lease or cancel [nothing written]
```

`Clean` means `done_gen = dirty_gen`, `Dirty` means `done_gen < dirty_gen`. **`Evaluating` is not stored.** It exists only in the worker's memory, so a crash cannot leave a row stuck in it.

- SCHEDULE raises `required_watermark` to the greater version of each stream.
- The evaluator waits until `applied` covers that watermark before it pins a view.
- From each marked account it finds affected subjects in both the previously evaluated view and the current one, so that a reversal or reorg reaches the alerts it affects.
- EVALUATE sets `done_gen` to the generation it read, never to the latest.
- Running out of work budget is part of the result: the evaluation is stored as truncated. Cancellation and timeouts store nothing.

## Alert

```mermaid
stateDiagram-v2
    [*] --> Open: score reaches the threshold, no open alert for the key [EVALUATE]
    Open --> Open: new evidence attaches [EVALUATE]
    Open --> InReview: an investigator takes it into a case [CASE]
    InReview --> InReview: new evidence attaches [EVALUATE]
    InReview --> Closed: disposition and rationale [CASE]
    Closed --> [*]
```

- **Evidence withdrawn** is a marker EVALUATE may set in any state after a reversal or reorg. It never changes the state or a decision.
- A closed alert is never reopened. Materially new evidence opens a new alert linked through `previous_alert_id`.

## Stream

```mermaid
stateDiagram-v2
    [*] --> Following
    Following --> Halted: unknown type or version, gap or poison event [none]
    Halted --> Following: new code, or an operator's decision [DISPOSE]
```

A halted stream is reported as stale. Other streams continue. Events are never edited or deleted.

## From request to alert

```mermaid
sequenceDiagram
    participant C as Client
    participant A as api
    participant DB as PostgreSQL
    participant P as graph applier
    participant S as scheduler
    participant E as evaluator

    C->>A: POST /api/v1/transfers with Idempotency-Key
    A->>DB: WRITE
    DB-->>A: committed
    A-->>C: 201 with receipt
    DB-->>P: NOTIFY hint, and a 1 s poll
    P->>DB: read events after applied
    P->>P: apply one event as one batch
    S->>DB: read events after scheduled, up to applied
    S->>DB: SCHEDULE
    E->>DB: read a dirty row
    E->>P: query a view covering required_watermark
    E->>DB: EVALUATE
```

The answer to the client does not wait for the graph. A client that must see its own write:

1. reads `streamVersion` from the receipt;
2. polls `/api/v1/graph/status` until `appliedVersion` of that stream reaches it;
3. queries with that reply's `watermarkToken` as `minWatermark`.

## Crash between evaluating and committing

1. Nothing was written: the row still has `done_gen < dirty_gen`.
2. A new holder runs ACQUIRE and gets a higher token.
3. It applies events until `applied` covers every stream's `scheduled`, then takes the row.
4. It evaluates and commits. Evaluation, alert and `done_gen` are one transaction, so there is no half state and no second alert.
5. If the old worker was only paused and now tries to commit, its token no longer matches and it writes nothing.

## Handover and readiness

Every instance builds and tails its own graph; only the lease holder writes. An instance is ready when each stream is caught up or explicitly halted. **Readiness does not require the lease**, or a rolling upgrade would deadlock.

## Limits and open questions

- A pattern that appears and is reversed before it is evaluated raises no alert: evaluation uses a view at least as new as required, not exactly that one.
- **For Phase 3:** lease duration, renewal interval and database timeouts are measured, keeping renewal under half the duration.
- **For Phase 4:** a row whose evaluation always fails would be retried forever. Proposed: it is never marked done, is retried with backoff and is reported by a metric and an alert; Phase 4's migration adds the columns.
- **For Phase 4:** what counts as materially new evidence on a closed alert.
