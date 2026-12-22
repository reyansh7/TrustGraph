#!/usr/bin/env bash
# Builds the schema in a fresh database and runs the tests. For the compose test database only.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")"
database=tg_contracts_test
dropdb --if-exists --force "$database"
createdb "$database"
export PGDATABASE="$database"
for file in [0-9]*.sql; do
  if [ -e "$file" ]; then psql -q -v ON_ERROR_STOP=1 -f "$file"; fi
done
psql -q -v ON_ERROR_STOP=1 -f invariants_test.sql
bash concurrency_test.sh
