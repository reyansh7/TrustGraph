#!/usr/bin/env bash
# I16: writer 1 takes the next ledger version and rolls back while writer 2 waits.
# Writer 2 must get that same number, so a rollback leaves no gap. A sequence would fail this.
# Usage: concurrency_test.sh [ROLLBACK|COMMIT]   (COMMIT shows the test can fail)
set -euo pipefail
ending="${1:-ROLLBACK}"
query() { psql -qAt -v ON_ERROR_STOP=1 -c "$1"; }

take="UPDATE stream_heads SET version = version + 1 WHERE stream_id = 'ledger' RETURNING version;"
event="INSERT INTO domain_events SELECT gen_random_uuid(), stream_id, version, 'TransferRecorded', 1,
  clock_timestamp(), repeat('0', 31) || '1', '\x7b7d' FROM stream_heads WHERE stream_id = 'ledger';"
head="$(query "SELECT version FROM stream_heads WHERE stream_id = 'ledger'")"

coproc WRITER1 { psql -qAt -v ON_ERROR_STOP=1; }
writer1_pid=$WRITER1_PID
printf 'BEGIN;\n%s\n' "$take" >&"${WRITER1[1]}"
read -r -t 10 first <&"${WRITER1[0]}"

result="$(mktemp)"
printf 'BEGIN;\n%s\n%s\nCOMMIT;\n' "$take" "$event" | PGAPPNAME=writer2 psql -qAt -v ON_ERROR_STOP=1 >"$result" &
writer2_pid=$!

blocked=0
for _ in $(seq 1 100); do
  blocked="$(query "SELECT count(*) FROM pg_stat_activity WHERE application_name = 'writer2' AND wait_event_type = 'Lock'")"
  if [ "$blocked" = 1 ]; then break; fi
  sleep 0.1
done

if [ "$ending" = COMMIT ]; then printf '%s\n' "$event" >&"${WRITER1[1]}"; fi
printf '%s;\n\\q\n' "$ending" >&"${WRITER1[1]}"
wait "$writer1_pid"
wait "$writer2_pid"
second="$(cat "$result")"

if [ "$blocked" != 1 ]; then echo "I16 FAILED: writer 2 was never blocked by writer 1"; exit 1; fi
if [ "$first" != "$((head + 1))" ] || [ "$second" != "$first" ]; then
  echo "I16 FAILED: head was $head, writer 1 took $first, writer 2 got $second"; exit 1
fi
gaps="$(query "SELECT max(version) - count(*) FROM domain_events WHERE stream_id = 'ledger'")"
if [ "$gaps" != 0 ]; then echo "I16 FAILED: $gaps missing ledger versions"; exit 1; fi
echo "I16 ok: writer 2 waited, then received version $second"
