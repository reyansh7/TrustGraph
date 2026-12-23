#!/bin/bash
# Run by the postgres image once, on an empty data directory. On an existing server an operator runs the same
# statements: a role that owns the database and may create roles, and Keycloak's own database.
set -euo pipefail

# psql would carry on past a file it cannot read, and create a login nobody can use. The image does not run this
# again on a directory it has already set up, so the volume must go before the next attempt.
for secret in migrator_password keycloak_db_password; do
  file="/run/secrets/$secret"
  [ -r "$file" ] && [ -s "$file" ] || { echo "$file is missing, empty or unreadable: fix it and remove the volume" >&2; exit 1; }
done

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres <<'SQL'
-- A failing statement is otherwise written to the server log, password and all.
SET log_min_error_statement = panic;
-- Read inside psql, so that a password is never an argument of a process.
\set migrator `cat /run/secrets/migrator_password`
\set keycloak `cat /run/secrets/keycloak_db_password`
CREATE ROLE migrator LOGIN CREATEROLE PASSWORD :'migrator';
CREATE DATABASE trustgraph OWNER migrator;
CREATE ROLE keycloak LOGIN PASSWORD :'keycloak';
CREATE DATABASE keycloak OWNER keycloak;
-- The services have no business in the identity provider database.
REVOKE CONNECT ON DATABASE keycloak FROM PUBLIC;
SQL
