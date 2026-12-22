# Data representation

How every value looks on the wire, in PostgreSQL and in the engine. All three layers must agree byte for byte. Test values are in [`contracts/vectors`](../../contracts/vectors/).

Records: [0008](../adr/0008-assets-and-amount-width.md), [0030](../adr/0030-events-are-self-contained.md), [0031](../adr/0031-strict-wire-formats.md), [0032](../adr/0032-database-enforces-history.md).

## 1. Identifiers

| Rule | Detail |
|---|---|
| New records | UUIDv7 |
| Chain accounts and transfers | UUIDv5, so re-indexing gives the same IDs |
| Bytes | 16 bytes in RFC 9562 order (the order of the text form) |
| Ordering | unsigned, byte by byte |
| Text | lowercase `8-4-4-4-12`. Events require lowercase; the API accepts either case and stores lowercase |

**.NET pitfall:** `Guid.ToByteArray()` reverses the first three fields. Use `ToByteArray(bigEndian: true)` and `new Guid(bytes, bigEndian: true)`. The `id_order` vector fails if this is forgotten.

## 2. Amounts

| Layer | Form |
|---|---|
| Wire | string matching `^(0\|[1-9][0-9]{0,77})$`, at most 2^256-1 |
| PostgreSQL | `numeric(78,0)`, read and written as `BigInteger` |
| Engine | two `uint64` (`lo`, `hi`); 2^128 or more becomes `lo = hi = 0` with `AMOUNT_OUT_OF_RANGE` |

Rejected before SQL: JSON numbers, signs, exponents, fractions, leading zeros, spaces and newlines. `numeric(78,0)` would silently round `1.5` to `2`.

The match must cover the whole string. In Python and PCRE, `$` also matches before a final newline; use a full match.

A ledger amount is above zero. A chain amount may be zero.

**Out-of-range amounts.** The engine does not know the value, so no layer may print it as `"0"`. Anything shown to a person or returned by an API reads the exact amount from PostgreSQL by transfer ID; where that is not possible, the amount field is left empty and the flag is set.

## 3. Time

| Rule | Detail |
|---|---|
| Wire | `YYYY-MM-DDTHH:MM:SS[.f]Z` with 0 to 6 fraction digits |
| Canonical (hashing) | always 6 fraction digits |
| Rejected | offsets such as `+05:30`, leap seconds (`:60`), 7 or more fraction digits |
| Engine | `int64` microseconds since 1970-01-01T00:00:00Z |

`occurred_at` is when money moved. `recorded_at` is when the system learned of it. Queries order by `occurred_at`; history is versioned by stream.

## 4. Streams and watermarks

| Stream | Code | Carries |
|---|---|---|
| `ledger` | 1 | transfers, reversals, imports, relationships |
| `reference` | 2 | policy activations, hub list. Never reaches the engine |
| `chain:1` | 3 | chain segments |

Versions run from 1 to 2^53-1 with no gaps.

A **watermark token** is base64url, without padding, of canonical JSON `{"e":<epoch>,"s":{<stream>:<version>}}` listing all three streams. Clients treat it as opaque. The **epoch** is kept in `platform_state`, starts at 1 and increases after a restore from backup. A token from another epoch is refused with `WATERMARK_EPOCH_MISMATCH`, so a client can never wait for history that no longer exists.

## 5. Chain records

| Field | Stored as | Text form |
|---|---|---|
| Address | 20 bytes | `0x` + 40 lowercase hex; checksum case is for display |
| Block and transaction hash | 32 bytes | `0x` + 64 lowercase hex |
| Block number | `bigint` | decimal string |
| Transaction and log index | `int` | number |
| Value | `uint256` in `numeric(78,0)` | decimal string |
| Time | block header seconds | RFC 3339 |
| `source_system` | text | `eip155:1` |
| `external_id` | text | `<blockHash>:<logIndex>` |

The UUIDv5 namespace is `211fffd3-6226-51f1-b4ad-ef368a9fcfb9` (UUIDv5 of `urn:trustgraph:chain:v1` in the URL namespace).

| ID | Name hashed |
|---|---|
| account | `eip155:<chainId>:<address>` |
| transfer | `eip155:<chainId>:<blockHash>:<logIndex>` |

Assets are registry entries created by an administrator, so they have UUIDv7 IDs and are unique by `(chain_id, contract_address)`. Token symbols are untrusted text.

## 6. Canonical JSON and hashes

Hashed bytes are canonical JSON per [RFC 8785](https://www.rfc-editor.org/rfc/rfc8785): keys sorted, no whitespace, UTF-8. UUIDs are lowercase, amounts are strings and times have six fraction digits. Phase 0 schemas put no non-integer numbers in hashed content.

**`content_hash`** is SHA-256 of an object with exactly these keys:

`sourceSystem`, `externalId`, `sourceAccountId`, `destinationAccountId`, `assetId`, `amountBaseUnits`, `occurredAt`, `reversesTransferId`

`reversesTransferId` is `null` for an ordinary transfer. The key is never left out.

**`request_hash`** is SHA-256 of `{"body": ..., "method": "POST", "path": "/api/v1/..."}`. The path has no query string and any ID in it is lowercase. The body is the parsed request with IDs lowercased and times in canonical form, so a retry that only reformats them still matches.

## 7. Idempotency and provenance

- Every `POST` needs an `Idempotency-Key` of 1 to 200 characters, scoped to the client.
- Write order, in one transaction:
  1. authorise and validate;
  2. look up the key: the same request returns the stored response, a different one gets `409 IDEMPOTENCY_KEY_REUSED`;
  3. for an account, a transfer or a reversal, look up `(source_system, external_id)`: the same content returns `200` with the existing IDs (and, for a transfer or reversal, the original receipt) and stores the key; for an account the content is its `entityId`, and for the others the `content_hash`; different content gets `409 EXTERNAL_ID_CONFLICT`. `ALREADY_REVERSED` therefore means a reversal under a different external ID;
  4. insert the key with its complete response, then the records;
  5. lock the stream head, assign the version, insert the intervals and the event; commit. Entities and accounts change no graph: they commit after step 4.
- A unique violation on the key or the external ID means another request got there first. Roll the whole transaction back and run it again from the start; the lookups then find what was committed.
- Only successful responses are stored. A refused request stores nothing, so the client may correct it and use the same key.
- The stored response holds only what is known before the lock: IDs. It never holds a stream version or import counts. `GET /receipts/{id}` reports both.
- Every record carries its ingesting principal and time. Accounts and transfers carry their source and external ID, relationships their source. Entities and accounts change no graph, so they have no event and no receipt.

**Imports.** A body that is not a list of 1 to 1000 objects is refused whole with `400`; an object that fails validation is quarantined on its own. `accepted + rejected = submitted`. An item identical to a stored transfer is rejected as `DUPLICATE`. Accepted items go in one `TransfersImported` event. If none is accepted, there is no event and no new version, and the receipt has no event ID.

## 8. Who enforces what

**The database** ([`contracts/sql`](../../contracts/sql/001_core.sql), [record 0032](../adr/0032-database-enforces-history.md)): amount range; ledger amounts above zero between different accounts, with a receipt; unique external IDs; a reversal targets an ordinary ledger transfer, mirrors it and happens once; intervals do not overlap, at most one is open and a closed one never changes; stream versions have no gaps and each has an event; the API role can add history but not rewrite it.

**The application**, because no constraint expresses it well. Phase 2 tests these:

- A chain transfer's accounts belong to the same chain.
- A superseding relationship has the same `kind` as the one it replaces.
- A relationship's ends refer to existing entities or accounts.
- An interval's versions are the ones its transaction assigned.
- An import writes an event exactly when something was accepted.
- The chain rules in [graph semantics §2.3](graph-semantics.md#23-rules-chain-data-must-obey).
