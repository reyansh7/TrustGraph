#!/usr/bin/env bash
# Checks that the Trust Graph toolchain is present and new enough.
# Prints one line per tool and exits 1 if any check fails.
# Uses only bash builtins, so it also works on a minimal PATH.
set -u

failed=0

report_failure() {
  printf 'FAIL %s\n' "$1"
  failed=1
}

# check <command> <minimum major.minor, or "-"> <arguments that print the version>
check() {
  local tool="$1" minimum="$2" output
  shift 2

  if ! command -v "$tool" >/dev/null 2>&1; then
    report_failure "$tool: not found"
    return
  fi
  if ! output="$("$tool" "$@" 2>&1)" || [[ ! $output =~ ([0-9]+)\.([0-9]+)(\.[0-9]+)? ]]; then
    report_failure "$tool: could not read version"
    return
  fi

  local version="${BASH_REMATCH[0]}"
  # 10# stops bash from reading a part such as "08" as an octal number.
  local major=$((10#${BASH_REMATCH[1]})) minor=$((10#${BASH_REMATCH[2]}))
  if [[ $minimum != - ]]; then
    local minimum_major="${minimum%%.*}" minimum_minor="${minimum#*.}"
    if ((major < minimum_major || (major == minimum_major && minor < minimum_minor))); then
      report_failure "$tool $version is older than $minimum"
      return
    fi
  fi
  printf 'ok   %s %s\n' "$tool" "$version"
}

check gcc 13.0 -dumpfullversion
check g++ 13.0 -dumpfullversion
check clang - --version
check cmake 3.28 --version
check ninja - --version
check dotnet 10.0 --version
check python3 3.11 --version
check buf - --version

exit "$failed"
