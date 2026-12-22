-- Reference schema, Phase 0: the ledger write path. It defines what the database itself guarantees.
-- Phase 2 expresses it as EF Core migrations, which must keep these tests passing.
-- Not here yet: risk, alert, case, audit, integrity, chain-cursor and session tables.

CREATE EXTENSION IF NOT EXISTS btree_gist;  -- ships with PostgreSQL; needed for the overlap constraint

CREATE TABLE platform_state (
  singleton boolean PRIMARY KEY DEFAULT true CONSTRAINT platform_state_singleton CHECK (singleton),
  epoch integer NOT NULL CONSTRAINT platform_state_epoch CHECK (epoch >= 1));  -- raised after a restore
INSERT INTO platform_state (epoch) VALUES (1);

CREATE TABLE entities (
  id uuid PRIMARY KEY,
  kind text NOT NULL CHECK (kind IN ('person', 'organisation')),
  display_name text NOT NULL,
  ingested_by text NOT NULL,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp());

CREATE TABLE accounts (
  id uuid PRIMARY KEY,
  entity_id uuid REFERENCES entities (id),
  source_system text, external_id text,
  chain_id bigint, address bytea,
  ingested_by text NOT NULL,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  UNIQUE (source_system, external_id),
  UNIQUE (chain_id, address),
  CONSTRAINT accounts_shape CHECK (
    (chain_id IS NULL AND address IS NULL AND source_system IS NOT NULL AND external_id IS NOT NULL)
    OR (chain_id IS NOT NULL AND address IS NOT NULL AND octet_length(address) = 20
        AND source_system IS NULL AND external_id IS NULL)));

CREATE TABLE import_batches (
  id uuid PRIMARY KEY,
  client_id text NOT NULL,
  item_count integer NOT NULL CHECK (item_count BETWEEN 1 AND 1000),
  accepted_count integer NOT NULL CHECK (accepted_count >= 0),
  rejected_count integer NOT NULL CHECK (rejected_count >= 0),
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  CONSTRAINT import_batches_reconciled CHECK (accepted_count + rejected_count = item_count));

CREATE TABLE quarantine (
  id uuid PRIMARY KEY,
  import_batch_id uuid NOT NULL REFERENCES import_batches (id),
  item_index integer NOT NULL,
  error_code text NOT NULL,
  raw_item bytea NOT NULL,
  UNIQUE (import_batch_id, item_index));

-- event_id is null only for an import in which nothing was accepted: no event is written then.
CREATE TABLE ingestion_receipts (
  id uuid PRIMARY KEY,
  client_id text NOT NULL,
  event_id uuid,
  import_batch_id uuid REFERENCES import_batches (id),
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  CONSTRAINT ingestion_receipts_has_event CHECK (event_id IS NOT NULL OR import_batch_id IS NOT NULL));

CREATE TABLE assets (
  id uuid PRIMARY KEY,
  kind text NOT NULL CHECK (kind IN ('fiat', 'erc20')),
  code text, chain_id bigint, contract_address bytea,
  decimals smallint NOT NULL CHECK (decimals BETWEEN 0 AND 77),
  CONSTRAINT assets_shape CHECK (
    (kind = 'fiat' AND code IS NOT NULL AND chain_id IS NULL AND contract_address IS NULL)
    OR (kind = 'erc20' AND chain_id IS NOT NULL AND contract_address IS NOT NULL
        AND octet_length(contract_address) = 20)));
CREATE UNIQUE INDEX assets_fiat_code ON assets (code) WHERE kind = 'fiat';
CREATE UNIQUE INDEX assets_token ON assets (chain_id, contract_address) WHERE kind = 'erc20';

-- numeric(78,0) rounds a fraction instead of refusing it: amounts are validated as text before SQL.
CREATE TABLE transfers (
  id uuid PRIMARY KEY,
  source_account_id uuid NOT NULL REFERENCES accounts (id),
  destination_account_id uuid NOT NULL REFERENCES accounts (id),
  asset_id uuid NOT NULL REFERENCES assets (id),
  amount numeric(78, 0) NOT NULL CONSTRAINT transfers_amount_range CHECK (amount >= 0 AND amount <=
    115792089237316195423570985008687907853269984665640564039457584007913129639935),
  occurred_at timestamptz NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  source_kind text NOT NULL CHECK (source_kind IN ('ledger', 'chain')),
  source_system text NOT NULL, external_id text NOT NULL,
  content_hash bytea NOT NULL CHECK (octet_length(content_hash) = 32),
  reverses_transfer_id uuid UNIQUE REFERENCES transfers (id),
  receipt_id uuid REFERENCES ingestion_receipts (id),
  ingested_by text NOT NULL,
  chain_id bigint, block_number bigint, block_hash bytea, tx_hash bytea, transaction_index integer, log_index integer,
  UNIQUE (source_system, external_id),
  UNIQUE (chain_id, block_hash, log_index),
  CONSTRAINT transfers_ledger_amount_positive CHECK (source_kind = 'chain' OR amount > 0),
  CONSTRAINT transfers_ledger_distinct_accounts CHECK (source_kind = 'chain' OR source_account_id <> destination_account_id),
  CONSTRAINT transfers_ledger_has_receipt CHECK (source_kind = 'chain' OR receipt_id IS NOT NULL),
  CONSTRAINT transfers_chain_fields CHECK (
    num_nonnulls(chain_id, block_number, block_hash, tx_hash, transaction_index, log_index)
    = CASE source_kind WHEN 'chain' THEN 6 ELSE 0 END),
  CONSTRAINT transfers_hash_lengths CHECK (octet_length(block_hash) = 32 AND octet_length(tx_hash) = 32));

CREATE TABLE relationship_observations (
  id uuid PRIMARY KEY,
  kind text NOT NULL,
  from_id uuid NOT NULL, to_id uuid NOT NULL,
  observed_at timestamptz NOT NULL,
  valid_from timestamptz NOT NULL,
  valid_to timestamptz CHECK (valid_to > valid_from),
  state text NOT NULL CHECK (state IN ('observed', 'verified', 'disputed')),
  source_system text NOT NULL,
  evidence_ref text,
  supersedes_id uuid UNIQUE REFERENCES relationship_observations (id),
  receipt_id uuid NOT NULL REFERENCES ingestion_receipts (id),
  ingested_by text NOT NULL,
  recorded_at timestamptz NOT NULL DEFAULT clock_timestamp());

CREATE TABLE stream_heads (
  stream_id text PRIMARY KEY CHECK (stream_id IN ('ledger', 'reference', 'chain:1')),
  version bigint NOT NULL DEFAULT 0 CHECK (version BETWEEN 0 AND 9007199254740991));
INSERT INTO stream_heads (stream_id) VALUES ('ledger'), ('reference'), ('chain:1');

-- Half-open: visible from from_version up to, not including, to_version.
CREATE TABLE visibility_intervals (
  subject_id uuid NOT NULL,
  stream_id text NOT NULL REFERENCES stream_heads,
  from_version bigint NOT NULL CHECK (from_version >= 1),
  to_version bigint CONSTRAINT visibility_interval_order CHECK (to_version > from_version),
  PRIMARY KEY (subject_id, stream_id, from_version));
CREATE UNIQUE INDEX visibility_one_open ON visibility_intervals (subject_id) WHERE to_version IS NULL;
ALTER TABLE visibility_intervals ADD CONSTRAINT visibility_no_overlap
  EXCLUDE USING gist (subject_id WITH =, stream_id WITH =, int8range(from_version, to_version) WITH &&);

CREATE TABLE domain_events (
  event_id uuid PRIMARY KEY,
  stream_id text NOT NULL REFERENCES stream_heads,
  version bigint NOT NULL CHECK (version >= 1),
  type text NOT NULL,
  schema_version integer NOT NULL,
  recorded_at timestamptz NOT NULL,
  trace_id text NOT NULL,
  payload_bytes bytea NOT NULL,
  UNIQUE (stream_id, version));
-- Deferred: the receipt is written before the version, and so before the event, exists.
ALTER TABLE ingestion_receipts ADD CONSTRAINT ingestion_receipts_event
  FOREIGN KEY (event_id) REFERENCES domain_events (event_id) DEFERRABLE INITIALLY DEFERRED;

CREATE TABLE idempotency_keys (
  client_id text NOT NULL,
  key text NOT NULL CHECK (char_length(key) BETWEEN 1 AND 200),
  request_hash bytea NOT NULL CHECK (octet_length(request_hash) = 32),
  response_status integer NOT NULL CONSTRAINT idempotency_keys_success_only CHECK (response_status BETWEEN 200 AND 299),
  response_body bytea NOT NULL,
  created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
  PRIMARY KEY (client_id, key));

CREATE TABLE leases (
  name text PRIMARY KEY,
  owner_id uuid NOT NULL,
  fencing_token bigint NOT NULL,
  expires_at timestamptz NOT NULL);

CREATE TABLE projection_checkpoints (
  projector text NOT NULL,
  stream_id text NOT NULL REFERENCES stream_heads,
  scheduled_version bigint NOT NULL,
  PRIMARY KEY (projector, stream_id));

CREATE TABLE evaluation_queue (
  account_id uuid NOT NULL,
  window_bucket bigint NOT NULL,
  dirty_gen bigint NOT NULL,
  done_gen bigint NOT NULL DEFAULT 0,
  required_watermark jsonb NOT NULL,
  done_watermark jsonb,
  PRIMARY KEY (account_id, window_bucket),
  CONSTRAINT evaluation_queue_done_not_ahead CHECK (done_gen <= dirty_gen));

-- ---- rules a row constraint cannot express ----

CREATE FUNCTION violate(rule text, detail text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  RAISE EXCEPTION '%: %', rule, detail USING ERRCODE = 'check_violation', CONSTRAINT = rule;
END $$;

CREATE FUNCTION check_reversal() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE original transfers%ROWTYPE;
BEGIN
  SELECT * INTO original FROM transfers WHERE id = NEW.reverses_transfer_id;
  IF NOT FOUND THEN RETURN NEW; END IF;  -- the foreign key reports it
  IF NEW.source_kind <> 'ledger' OR original.source_kind <> 'ledger' OR original.reverses_transfer_id IS NOT NULL THEN
    PERFORM violate('transfers_reversal_target', 'only an ordinary ledger transfer can be reversed');
  END IF;
  IF NEW.asset_id <> original.asset_id OR NEW.amount <> original.amount
     OR NEW.source_account_id <> original.destination_account_id
     OR NEW.destination_account_id <> original.source_account_id THEN
    PERFORM violate('transfers_reversal_mirrors', 'a reversal returns the same asset and amount');
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER transfers_reversal BEFORE INSERT ON transfers
  FOR EACH ROW WHEN (NEW.reverses_transfer_id IS NOT NULL) EXECUTE FUNCTION check_reversal();

CREATE FUNCTION check_interval_update() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.to_version IS NOT NULL OR NEW.to_version IS NULL
     OR (NEW.subject_id, NEW.stream_id, NEW.from_version) IS DISTINCT FROM (OLD.subject_id, OLD.stream_id, OLD.from_version) THEN
    PERFORM violate('visibility_closed_is_final', 'the only change to an interval is closing an open one');
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER visibility_history BEFORE UPDATE ON visibility_intervals
  FOR EACH ROW EXECUTE FUNCTION check_interval_update();

-- Versions have no gaps: the head moves by one, and each value it takes has an event at commit.
CREATE FUNCTION check_head_step() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.stream_id <> OLD.stream_id OR NEW.version <> OLD.version + 1 THEN
    PERFORM violate('stream_heads_next_version', 'a stream head advances by exactly one');
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER stream_heads_step BEFORE UPDATE ON stream_heads FOR EACH ROW EXECUTE FUNCTION check_head_step();

CREATE FUNCTION check_head_has_event() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM domain_events WHERE stream_id = NEW.stream_id AND version = NEW.version) THEN
    PERFORM violate('stream_heads_version_has_event', NEW.stream_id || ' version ' || NEW.version);
  END IF;
  RETURN NULL;
END $$;
CREATE CONSTRAINT TRIGGER stream_heads_event AFTER UPDATE ON stream_heads
  DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_head_has_event();

CREATE FUNCTION check_event_version() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.version IS DISTINCT FROM (SELECT version FROM stream_heads WHERE stream_id = NEW.stream_id) THEN
    PERFORM violate('domain_events_version_is_head', 'an event takes the version this transaction assigned');
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER domain_events_version BEFORE INSERT ON domain_events
  FOR EACH ROW EXECUTE FUNCTION check_event_version();

-- ---- the API's database role: it can add history, not rewrite it ----

DO $$ BEGIN
  IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'tg_api') THEN CREATE ROLE tg_api; END IF;
END $$;
GRANT SELECT, INSERT ON entities, accounts, assets, transfers, relationship_observations, import_batches, quarantine,
  ingestion_receipts, visibility_intervals, domain_events, idempotency_keys TO tg_api;
GRANT UPDATE (to_version) ON visibility_intervals TO tg_api;
GRANT SELECT, UPDATE (version) ON stream_heads TO tg_api;
GRANT SELECT ON platform_state TO tg_api;
