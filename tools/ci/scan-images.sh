#!/usr/bin/env bash
# Bill of materials and vulnerability scan of the images the Compose file builds, after they are built.
# Fails on a HIGH or CRITICAL finding that has a fix, on an image that runs as root, and on any vulnerability
# govulncheck can reach in the Caddy binary built here. There is no ignore list. Findings without a fix, and the
# other images the Compose file runs, are reported for information.
# Usage: scan-images.sh <directory holding trivy and syft> [directory for the bills of materials]
set -euo pipefail

bin="${1:?usage: scan-images.sh <tool directory> [sbom directory]}"
sboms="${2:-}"
govulncheck=golang.org/x/vuln/cmd/govulncheck@v1.11.0
go_image="$(sed -n 's/^FROM --platform=\$BUILDPLATFORM \([^ ]*\) AS build$/\1/p' deploy/compose/caddy/Dockerfile)"
: "${go_image:?the Go image is not named in deploy/compose/caddy/Dockerfile}"
failed=0

# Trivy reads these from the working directory, and either could hide a finding.
for file in .trivyignore .trivyignore.yaml trivy.yaml trivy-secret.yaml; do
  [ ! -e "$file" ] || { echo "$file would hide findings: there is no ignore list" >&2; exit 2; }
done

# Every image the Compose file runs: those named trustgraph-* are built here and gated, the rest are published.
images="$(docker compose -f deploy/compose/compose.yml config --images | sort -u)"
ours="$(grep '^trustgraph' <<<"$images")"
published="$(grep -v '^trustgraph' <<<"$images")"

for image in $ours; do
  echo "== $image"
  user="$(docker image inspect --format '{{.Config.User}}' "$image")"
  case "${user%%:*}" in
    "" | 0 | root) echo "$image runs as root"; failed=1 ;;
  esac
  if [ -n "$sboms" ]; then
    mkdir -p "$sboms"
    "$bin/syft" scan "docker:$image" --quiet -o "spdx-json=$sboms/$image.spdx.json"
  else
    "$bin/syft" scan "docker:$image" --quiet -o syft-table # kept in the build log
  fi
  "$bin/trivy" image --quiet --scanners vuln,secret --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1 "$image" || failed=1
  echo "== $image, with findings that have no fix (reported only)"
  "$bin/trivy" image --quiet --scanners vuln --severity HIGH,CRITICAL "$image"
done

# Trivy's gate leaves out findings without a fix. The binary built here is also held to govulncheck, which does not.
echo "== govulncheck: the Caddy binary"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
container="$(docker create trustgraph-caddy)"
docker cp "$container:/usr/bin/caddy" "$work/caddy"
docker rm "$container" >/dev/null
chmod 755 "$work"
docker run --rm -v "$work:/scan:ro" "$go_image" \
  sh -c "go install $govulncheck && /go/bin/govulncheck -mode=binary /scan/caddy" || failed=1

# Images used as published: reported and not gated, since only their publishers can rebuild them.
for image in $published; do
  echo "== $image (reported only)"
  "$bin/trivy" image --quiet --scanners vuln --severity HIGH,CRITICAL "$image"
done

exit "$failed"
