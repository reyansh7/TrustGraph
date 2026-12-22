#!/usr/bin/env bash
# Fails when contracts/proto changed incompatibly since the given commit.
# Usage: buf_breaking.sh <base commit or ref>
set -euo pipefail

base=$(git rev-parse --verify --quiet "${1:?usage: buf_breaking.sh <base>}^{commit}") || {
  echo "ERROR: $1 is not a commit in this repository" >&2
  exit 1
}
if ! git cat-file -e "$base:contracts/proto/buf.yaml" 2>/dev/null; then
  echo "SKIPPED: $1 holds no proto yet, so there is nothing to compare with"
  exit 0
fi

# The old files are streamed to buf as a tar archive, so nothing is written to disk.
git archive --format=tar "$base" contracts/proto |
  buf breaking contracts/proto --against '-#format=tar,subdir=contracts/proto'
echo "No breaking changes since $1"
