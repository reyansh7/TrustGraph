#!/usr/bin/env bash
# Compiles the ABI header as C and as C++. -Wpadded fails on any padding the header does not name.
# Usage: compile.sh [c-compiler c++-compiler]...   (default: gcc g++ clang clang++)
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../.."
flags=(-Wall -Wextra -Wpedantic -Werror -Wpadded -Iengine/include -c -o /dev/null)
if [ "$#" -eq 0 ]; then set -- gcc g++ clang clang++; fi
while [ "$#" -ge 2 ]; do
  "$1" -std=c11 "${flags[@]}" engine/tests/abi_check/check.c
  "$2" -std=c++20 "${flags[@]}" engine/tests/abi_check/check.cpp
  echo "ok: $1 $2"
  shift 2
done
