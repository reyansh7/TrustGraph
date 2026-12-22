#!/usr/bin/env bash
# Downloads a pinned release of a CI tool and checks its SHA-256 before using it.
# Usage: install-tool.sh <gitleaks|actionlint> <destination directory>
set -euo pipefail

tool="${1:?usage: install-tool.sh <tool> <destination>}"
destination="${2:?usage: install-tool.sh <tool> <destination>}"

case "$(uname -m)" in
  x86_64) arch=amd64 ;;
  aarch64) arch=arm64 ;;
  *) echo "unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac

github=https://github.com
case "$tool-$arch" in
  gitleaks-amd64)
    url=$github/gitleaks/gitleaks/releases/download/v8.30.1/gitleaks_8.30.1_linux_x64.tar.gz
    sum=551f6fc83ea457d62a0d98237cbad105af8d557003051f41f3e7ca7b3f2470eb ;;
  gitleaks-arm64)
    url=$github/gitleaks/gitleaks/releases/download/v8.30.1/gitleaks_8.30.1_linux_arm64.tar.gz
    sum=e4a487ee7ccd7d3a7f7ec08657610aa3606637dab924210b3aee62570fb4b080 ;;
  actionlint-amd64)
    url=$github/rhysd/actionlint/releases/download/v1.7.12/actionlint_1.7.12_linux_amd64.tar.gz
    sum=8aca8db96f1b94770f1b0d72b6dddcb1ebb8123cb3712530b08cc387b349a3d8 ;;
  actionlint-arm64)
    url=$github/rhysd/actionlint/releases/download/v1.7.12/actionlint_1.7.12_linux_arm64.tar.gz
    sum=325e971b6ba9bfa504672e29be93c24981eeb1c07576d730e9f7c8805afff0c6 ;;
  *) echo "unknown tool: $tool" >&2; exit 1 ;;
esac

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
curl -fsSL --retry 3 -o "$work/archive.tar.gz" "$url"
echo "$sum  $work/archive.tar.gz" | sha256sum -c - >/dev/null
mkdir -p "$destination"
tar -xzf "$work/archive.tar.gz" -C "$destination" "$tool"
