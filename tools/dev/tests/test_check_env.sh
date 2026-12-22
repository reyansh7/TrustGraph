#!/usr/bin/env bash
# Tests for tools/dev/check-env.sh. Stub tools replace the real ones, so the
# result does not depend on what this machine has installed.
set -u

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="$here/../check-env.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failures=0

# stub <dir> <name> <line it prints> [exit status]
stub() {
  printf '#!/bin/bash\nprintf "%%s\\n" "%s"\nexit %s\n' "$3" "${4:-0}" >"$1/$2"
  chmod +x "$1/$2"
}

# A directory in which every tool is present and exactly new enough or newer.
good_tools() {
  local dir="$work/$1"
  mkdir -p "$dir"
  stub "$dir" gcc "13.3.0"
  stub "$dir" g++ "13.3.0"
  stub "$dir" clang "Ubuntu clang version 18.1.3"
  stub "$dir" cmake "cmake version 3.28.3"
  stub "$dir" ninja "1.11.1"
  stub "$dir" dotnet "10.0.100"
  stub "$dir" python3 "Python 3.12.3"
  stub "$dir" buf "1.76.0"
  printf '%s\n' "$dir"
}

run() {
  out="$(PATH="$1" "$BASH" "$script" 2>&1)"
  status=$?
}

expect() {
  local name="$1" wanted_status="$2" wanted_text="$3"
  if [[ $status -eq $wanted_status && $out == *"$wanted_text"* ]]; then
    printf 'pass  %s\n' "$name"
  else
    printf 'FAIL  %s: wanted status %s containing "%s", got status %s:\n%s\n' \
      "$name" "$wanted_status" "$wanted_text" "$status" "$out"
    failures=$((failures + 1))
  fi
}

dir="$(good_tools all_present)"
run "$dir"
expect all_tools_present_passes 0 "ok   cmake 3.28.3"

dir="$(good_tools missing)"
rm "$dir/cmake"
run "$dir"
expect missing_tool_is_named 1 "FAIL cmake: not found"
expect missing_tool_does_not_stop_other_checks 1 "ok   buf 1.76.0"

dir="$(good_tools old_minor)"
stub "$dir" cmake "cmake version 3.27.9"
run "$dir"
expect older_minor_version_fails 1 "FAIL cmake 3.27.9 is older than 3.28"

dir="$(good_tools old_major)"
stub "$dir" gcc "12.4.0"
run "$dir"
expect older_major_version_fails 1 "FAIL gcc 12.4.0 is older than 13.0"

dir="$(good_tools newer_major)"
stub "$dir" cmake "cmake version 4.0.1"
run "$dir"
expect newer_major_with_smaller_minor_passes 0 "ok   cmake 4.0.1"

dir="$(good_tools no_sdk)"
stub "$dir" dotnet "No .NET SDKs were found." 145
run "$dir"
expect runtime_without_sdk_fails 1 "FAIL dotnet: could not read version"

if ((failures)); then
  printf '%s test(s) failed\n' "$failures"
  exit 1
fi
printf 'all tests passed\n'
