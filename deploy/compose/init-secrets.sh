#!/bin/bash
# Writes the secrets of one local deployment into deploy/compose/secrets/ (never committed).
# Needs bash and openssl. It refuses to replace secrets, because a database keeps the ones it was created with.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
out="$here/secrets"
if [ -e "$out" ]; then
  echo "$out already exists. To start again, remove it and the volumes (compose down --volumes)." >&2
  exit 1
fi

# Only the owner can reach into the directory. The files are readable to all inside it, because a container
# user is not the host user and Compose mounts a file as it is.
umask 077
work="$(mktemp -d "$here/.secrets.XXXXXX")"
trap 'rm -rf "$work"' EXIT

for name in postgres_password migrator_password api_db_password graph_db_password keycloak_db_password \
            keycloak_admin_password service_token web_client_secret cli_client_secret \
            ingrid_password rana_password data_protection_password; do
  openssl rand -hex 32 | tr -d '\n' > "$work/$name"
done

# The certificate that encrypts the cookie keys kept in the database.
openssl req -x509 -newkey rsa:3072 -sha256 -days 825 -nodes -subj "/CN=trustgraph-data-protection" \
  -keyout "$work/key.pem" -out "$work/certificate.pem" 2>/dev/null
openssl pkcs12 -export -inkey "$work/key.pem" -in "$work/certificate.pem" \
  -passout "file:$work/data_protection_password" -out "$work/data_protection.pfx"
rm "$work/key.pem" "$work/certificate.pem"

# The values are hexadecimal, so they need no escaping in sed or JSON.
script=""
for name in web_client_secret cli_client_secret ingrid_password rana_password; do
  script+="s/@@$name@@/$(cat "$work/$name")/g;"
done
# Through a file, so that no secret appears among the process arguments.
printf '%s' "$script" > "$work/render.sed"
sed -f "$work/render.sed" "$here/realm.template.json" > "$work/realm.json"
rm "$work/render.sed"

chmod 0444 "$work"/*
mv "$work" "$out"
trap - EXIT
echo "Secrets written to $out. The sign-in users are ingrid and rana; their passwords are in files there."
