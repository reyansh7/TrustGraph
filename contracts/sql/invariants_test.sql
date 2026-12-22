-- Each case starts from data proven valid, changes one thing, and must fail with exactly the
-- expected SQLSTATE and constraint. A case that fails for another reason fails the run.
\set ON_ERROR_STOP on
SET client_min_messages = notice;
\o /dev/null

CREATE FUNCTION pg_temp.expect_error(label text, statement text, state text, wanted text DEFAULT NULL)
RETURNS void LANGUAGE plpgsql AS $$
DECLARE got_state text; got_constraint text; got_message text;
BEGIN
  BEGIN
    EXECUTE statement;
    SET CONSTRAINTS ALL IMMEDIATE;  -- run deferred checks now, as a commit would
    RAISE EXCEPTION 'accepted' USING ERRCODE = 'TG000';
  EXCEPTION WHEN OTHERS THEN
    GET STACKED DIAGNOSTICS got_state = RETURNED_SQLSTATE, got_constraint = CONSTRAINT_NAME, got_message = MESSAGE_TEXT;
  END;
  IF got_state <> state OR coalesce(got_constraint, '') <> coalesce(wanted, '') THEN
    RAISE EXCEPTION '% FAILED: wanted % %, got % % (%)', label, state, coalesce(wanted, '-'), got_state,
      coalesce(nullif(got_constraint, ''), '-'), got_message;
  END IF;
  RAISE NOTICE '% ok', label;
END $$;

CREATE FUNCTION pg_temp.id(n int) RETURNS uuid LANGUAGE sql AS
  $$ SELECT ('0192f0c1-7a10-7000-8000-' || lpad(to_hex(n), 12, '0'))::uuid $$;

-- A ledger write in the documented order: receipt, record, stream head, interval, event.
CREATE FUNCTION pg_temp.ledger_write(n int, overrides jsonb DEFAULT '{}') RETURNS void LANGUAGE plpgsql AS $$
DECLARE head bigint; t transfers%ROWTYPE;
BEGIN
  INSERT INTO ingestion_receipts (id, client_id, event_id) VALUES (pg_temp.id(1000 + n), 'client', pg_temp.id(2000 + n));
  t := jsonb_populate_record(NULL::transfers, jsonb_build_object(
    'id', pg_temp.id(n), 'source_account_id', pg_temp.id(101), 'destination_account_id', pg_temp.id(102),
    'asset_id', pg_temp.id(201), 'amount', 100, 'occurred_at', '2027-01-01T10:00:00Z',
    'recorded_at', clock_timestamp(), 'source_kind', 'ledger', 'source_system', 'core', 'external_id', 'x' || n,
    'content_hash', '\x' || repeat('00', 32), 'receipt_id', pg_temp.id(1000 + n), 'ingested_by', 'client') || overrides);
  INSERT INTO transfers SELECT t.*;
  UPDATE stream_heads SET version = version + 1 WHERE stream_id = 'ledger' RETURNING version INTO head;
  INSERT INTO visibility_intervals VALUES (t.id, 'ledger', head, NULL);
  INSERT INTO domain_events VALUES (pg_temp.id(2000 + n), 'ledger', head, 'TransferRecorded', 1, clock_timestamp(),
    repeat('0', 31) || '1', '\x7b7d');
END $$;

CREATE FUNCTION pg_temp.chain_row(n int, log int, overrides jsonb DEFAULT '{}') RETURNS void LANGUAGE plpgsql AS $$
DECLARE t transfers%ROWTYPE;
BEGIN
  t := jsonb_populate_record(NULL::transfers, jsonb_build_object(
    'id', pg_temp.id(n), 'source_account_id', pg_temp.id(103), 'destination_account_id', pg_temp.id(104),
    'asset_id', pg_temp.id(202), 'amount', 5, 'occurred_at', '2027-01-01T10:00:00Z',
    'recorded_at', clock_timestamp(), 'source_kind', 'chain', 'source_system', 'eip155:1', 'external_id', 'c' || n,
    'content_hash', '\x' || repeat('00', 32), 'ingested_by', 'chain', 'chain_id', 1, 'block_number', 100,
    'block_hash', '\x' || repeat('11', 32), 'tx_hash', '\x' || repeat('22', 32), 'transaction_index', 0,
    'log_index', log) || overrides);
  INSERT INTO transfers SELECT t.*;
END $$;

INSERT INTO entities (id, kind, display_name, ingested_by) VALUES (pg_temp.id(1), 'organisation', 'Example', 'test');
INSERT INTO accounts (id, source_system, external_id, ingested_by)
  VALUES (pg_temp.id(101), 'core', 'a1', 'client'), (pg_temp.id(102), 'core', 'a2', 'client');
INSERT INTO accounts (id, chain_id, address, ingested_by)
  VALUES (pg_temp.id(103), 1, decode(repeat('aa', 20), 'hex'), 'chain'),
         (pg_temp.id(104), 1, decode(repeat('bb', 20), 'hex'), 'chain');
INSERT INTO assets (id, kind, code, decimals) VALUES (pg_temp.id(201), 'fiat', 'INR', 2);
INSERT INTO assets (id, kind, chain_id, contract_address, decimals)
  VALUES (pg_temp.id(202), 'erc20', 1, decode(repeat('cc', 20), 'hex'), 18);
SELECT pg_temp.ledger_write(1);
SELECT pg_temp.chain_row(2, 0);

-- amounts
SELECT pg_temp.expect_error('I1 ledger amount 0', $$ SELECT pg_temp.ledger_write(10, '{"amount": 0}') $$,
  '23514', 'transfers_ledger_amount_positive');
SELECT pg_temp.chain_row(11, 1, '{"amount": 0}');                                             -- I2 chain amount 0
SELECT pg_temp.expect_error('I3 amount 2^256', $$ SELECT pg_temp.chain_row(12, 2,
  '{"amount": 115792089237316195423570985008687907853269984665640564039457584007913129639936}') $$,
  '23514', 'transfers_amount_range');
SELECT pg_temp.chain_row(13, 3,
  '{"amount": 115792089237316195423570985008687907853269984665640564039457584007913129639935}'); -- 2^256-1
SELECT pg_temp.expect_error('I4 negative amount', $$ SELECT pg_temp.chain_row(14, 4, '{"amount": -1}') $$,
  '23514', 'transfers_amount_range');

DO $$  -- I5: why fractions are rejected before SQL
DECLARE stored numeric;
BEGIN
  PERFORM pg_temp.chain_row(15, 5);
  INSERT INTO transfers (id, source_account_id, destination_account_id, asset_id, amount, occurred_at, source_kind,
      source_system, external_id, content_hash, ingested_by, chain_id, block_number, block_hash, tx_hash,
      transaction_index, log_index)
    SELECT pg_temp.id(16), source_account_id, destination_account_id, asset_id, 1.5, occurred_at, source_kind,
      source_system, 'c16', content_hash, ingested_by, chain_id, block_number, block_hash, tx_hash, transaction_index, 6
    FROM transfers WHERE id = pg_temp.id(15);
  SELECT amount INTO stored FROM transfers WHERE id = pg_temp.id(16);
  IF stored <> 2 THEN RAISE EXCEPTION 'I5 FAILED: 1.5 stored as %', stored; END IF;
  RAISE NOTICE 'I5 ok';
END $$;

-- identity and reversal
SELECT pg_temp.expect_error('I6 same external id', $$ SELECT pg_temp.ledger_write(20, '{"external_id": "x1"}') $$,
  '23505', 'transfers_source_system_external_id_key');

CREATE FUNCTION pg_temp.reversal(n int, target int, overrides jsonb DEFAULT '{}') RETURNS void LANGUAGE sql AS $$
  SELECT pg_temp.ledger_write(n, jsonb_build_object('source_account_id', pg_temp.id(102),
    'destination_account_id', pg_temp.id(101), 'reverses_transfer_id', pg_temp.id(target)) || overrides)
$$;
SELECT pg_temp.expect_error('I25 reversal must mirror the amount', $$ SELECT pg_temp.reversal(21, 1, '{"amount": 99}') $$,
  '23514', 'transfers_reversal_mirrors');
SELECT pg_temp.expect_error('I25 reversal must swap the accounts', $$ SELECT pg_temp.reversal(21, 1,
  jsonb_build_object('source_account_id', pg_temp.id(101), 'destination_account_id', pg_temp.id(102))) $$,
  '23514', 'transfers_reversal_mirrors');
SELECT pg_temp.expect_error('I27 a chain transfer cannot be reversed', $$ SELECT pg_temp.reversal(21, 2) $$,
  '23514', 'transfers_reversal_target');
SELECT pg_temp.reversal(22, 1);
SELECT pg_temp.expect_error('I7 second reversal', $$ SELECT pg_temp.reversal(23, 1) $$,
  '23505', 'transfers_reverses_transfer_id_key');
SELECT pg_temp.expect_error('I26 a reversal cannot be reversed', $$ SELECT pg_temp.ledger_write(24,
  jsonb_build_object('reverses_transfer_id', pg_temp.id(22))) $$, '23514', 'transfers_reversal_target');

-- visibility history
SELECT pg_temp.expect_error('I8 second open interval',
  $$ INSERT INTO visibility_intervals VALUES (pg_temp.id(2), 'chain:1', 5, NULL),
                                             (pg_temp.id(2), 'chain:1', 9, NULL) $$, '23505', 'visibility_one_open');
INSERT INTO visibility_intervals VALUES (pg_temp.id(2), 'chain:1', 1, NULL);
UPDATE visibility_intervals SET to_version = 3 WHERE subject_id = pg_temp.id(2) AND to_version IS NULL;
INSERT INTO visibility_intervals VALUES (pg_temp.id(2), 'chain:1', 4, NULL);                  -- I8 reopen as a new row
SELECT pg_temp.expect_error('I9 empty interval',
  $$ INSERT INTO visibility_intervals VALUES (pg_temp.id(9), 'ledger', 3, 3) $$, '23514', 'visibility_interval_order');
SELECT pg_temp.expect_error('I20 closed interval cannot move', $$ UPDATE visibility_intervals SET to_version = 4
  WHERE subject_id = pg_temp.id(2) AND from_version = 1 $$, '23514', 'visibility_closed_is_final');
SELECT pg_temp.expect_error('I20 closed interval cannot reopen', $$ UPDATE visibility_intervals SET to_version = NULL
  WHERE subject_id = pg_temp.id(2) AND from_version = 1 $$, '23514', 'visibility_closed_is_final');
SELECT pg_temp.expect_error('I21 overlapping intervals',
  $$ INSERT INTO visibility_intervals VALUES (pg_temp.id(2), 'chain:1', 2, 3) $$, '23P01', 'visibility_no_overlap');

-- streams and events
SELECT pg_temp.expect_error('I10 duplicate stream version', $$ INSERT INTO domain_events
  SELECT pg_temp.id(3001), stream_id, version, type, schema_version, recorded_at, trace_id, payload_bytes
  FROM domain_events WHERE stream_id = 'ledger' AND version = (SELECT version FROM stream_heads WHERE stream_id = 'ledger') $$,
  '23505', 'domain_events_stream_id_version_key');
SELECT pg_temp.expect_error('I22 head cannot jump',
  $$ UPDATE stream_heads SET version = version + 2 WHERE stream_id = 'ledger' $$, '23514', 'stream_heads_next_version');
SELECT pg_temp.expect_error('I23 version without an event',
  $$ UPDATE stream_heads SET version = version + 1 WHERE stream_id = 'ledger' $$, '23514', 'stream_heads_version_has_event');
SELECT pg_temp.expect_error('I24 event that skips the head', $$ INSERT INTO domain_events VALUES (pg_temp.id(3002),
  'ledger', 999, 'TransferRecorded', 1, clock_timestamp(), repeat('0', 31) || '1', '\x7b7d') $$,
  '23514', 'domain_events_version_is_head');
SELECT pg_temp.expect_error('I30 receipt without its event', $$ INSERT INTO ingestion_receipts (id, client_id, event_id)
  VALUES (pg_temp.id(3003), 'client', pg_temp.id(3004)) $$, '23503', 'ingestion_receipts_event');

-- queue, idempotency, shapes
INSERT INTO evaluation_queue VALUES (pg_temp.id(101), 1, 2, 2, '{}', '{}');
SELECT pg_temp.expect_error('I12 done ahead of dirty',
  $$ INSERT INTO evaluation_queue VALUES (pg_temp.id(101), 2, 1, 2, '{}', NULL) $$, '23514', 'evaluation_queue_done_not_ahead');
INSERT INTO idempotency_keys VALUES ('client', 'k1', decode(repeat('00', 32), 'hex'), 201, '\x7b7d');
SELECT pg_temp.expect_error('I13 duplicate idempotency key',
  $$ INSERT INTO idempotency_keys VALUES ('client', 'k1', decode(repeat('00', 32), 'hex'), 201, '\x7b7d') $$,
  '23505', 'idempotency_keys_pkey');
SELECT pg_temp.expect_error('I28 only successes are stored',
  $$ INSERT INTO idempotency_keys VALUES ('client', 'k2', decode(repeat('00', 32), 'hex'), 409, '\x7b7d') $$,
  '23514', 'idempotency_keys_success_only');
SELECT pg_temp.expect_error('I14 ledger self-transfer', $$ SELECT pg_temp.ledger_write(30,
  jsonb_build_object('destination_account_id', pg_temp.id(101))) $$, '23514', 'transfers_ledger_distinct_accounts');
SELECT pg_temp.chain_row(31, 7, jsonb_build_object('destination_account_id', pg_temp.id(103)));   -- I14 chain self
SELECT pg_temp.expect_error('I15 chain row without log_index',
  $$ SELECT pg_temp.chain_row(32, 8, '{"log_index": null}') $$, '23514', 'transfers_chain_fields');
SELECT pg_temp.expect_error('I17 chain account address length', $$ INSERT INTO accounts (id, chain_id, address, ingested_by)
  VALUES (pg_temp.id(105), 1, decode(repeat('dd', 19), 'hex'), 'chain') $$, '23514', 'accounts_shape');
SELECT pg_temp.expect_error('I17 duplicate chain address', $$ INSERT INTO accounts (id, chain_id, address, ingested_by)
  VALUES (pg_temp.id(106), 1, decode(repeat('aa', 20), 'hex'), 'chain') $$, '23505', 'accounts_chain_id_address_key');
SELECT pg_temp.expect_error('I18 ledger transfer without a receipt',
  $$ SELECT pg_temp.ledger_write(33, '{"receipt_id": null}') $$, '23514', 'transfers_ledger_has_receipt');

INSERT INTO relationship_observations (id, kind, from_id, to_id, observed_at, valid_from, state, source_system,
    receipt_id, ingested_by)
  VALUES (pg_temp.id(401), 'owns', pg_temp.id(1), pg_temp.id(101), now(), now(), 'observed', 'core', pg_temp.id(1001), 'client');
CREATE FUNCTION pg_temp.supersede(n int) RETURNS void LANGUAGE sql AS $$
  INSERT INTO relationship_observations (id, kind, from_id, to_id, observed_at, valid_from, state, source_system,
      supersedes_id, receipt_id, ingested_by)
    SELECT pg_temp.id(n), kind, from_id, to_id, observed_at, valid_from, 'verified', source_system, id, receipt_id, ingested_by
    FROM relationship_observations WHERE id = pg_temp.id(401)
$$;
SELECT pg_temp.supersede(402);
SELECT pg_temp.expect_error('I19 superseding twice', $$ SELECT pg_temp.supersede(403) $$,
  '23505', 'relationship_observations_supersedes_id_key');

-- what the API role may not do
-- The helpers live in this session's temporary schema, which GRANT accepts only by its real name.
SELECT format('GRANT USAGE ON SCHEMA %I TO tg_api', nspname) FROM pg_namespace WHERE oid = pg_my_temp_schema() \g (format=unaligned tuples_only=on) /tmp/grant.sql
\i /tmp/grant.sql
SET ROLE tg_api;
SELECT pg_temp.expect_error('I11 update an event', $$ UPDATE domain_events SET type = 'x' $$, '42501');
SELECT pg_temp.expect_error('I11 delete an event', $$ DELETE FROM domain_events $$, '42501');
SELECT pg_temp.expect_error('I11 update a transfer', $$ UPDATE transfers SET amount = 1 $$, '42501');
SELECT pg_temp.expect_error('I11 delete a transfer', $$ DELETE FROM transfers $$, '42501');
SELECT pg_temp.expect_error('I29 change the epoch', $$ UPDATE platform_state SET epoch = 2 $$, '42501');
SELECT pg_temp.ledger_write(40);   -- the grants are enough for a whole write
RESET ROLE;
SELECT pg_temp.expect_error('I29 a second state row',
  $$ INSERT INTO platform_state (singleton, epoch) VALUES (true, 2) $$, '23505', 'platform_state_pkey');

\echo ALL INVARIANTS PASSED
