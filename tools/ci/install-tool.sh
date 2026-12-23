#!/usr/bin/env bash
# Downloads a pinned release of a CI tool and checks its SHA-256 before using it.
# Usage: install-tool.sh <gitleaks|actionlint|trivy|syft> <destination directory>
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
  # Trivy 0.69.4 was a malicious release (GHSA-69fq-xp46-6x23). Verify any new version before raising this.
  trivy-amd64)
    url=$github/aquasecurity/trivy/releases/download/v0.77.0/trivy_0.77.0_Linux-64bit.tar.gz
    sum=c9504e6ff8184b91e8e7266c84ad8538f76347f1e5488e07cb083855883cd9a6 ;;
  trivy-arm64)
    url=$github/aquasecurity/trivy/releases/download/v0.77.0/trivy_0.77.0_Linux-ARM64.tar.gz
    sum=fd74c0251b136a68532f1cdbe38c3a52c2da1b4f11b0b81f643babfbc36ca595 ;;
  syft-amd64)
    url=$github/anchore/syft/releases/download/v1.58.0/syft_1.58.0_linux_amd64.tar.gz
    sum=8bf6b1b9f1cd0b9eaca595f8f4b45f5d2815850a5b0f78d31fac0023772d24e8 ;;
  syft-arm64)
    url=$github/anchore/syft/releases/download/v1.58.0/syft_1.58.0_linux_arm64.tar.gz
    sum=3d9c44f7ce58599d3bd81461dfec1db79d0df5590485376831b079896448b1e2 ;;
  *) echo "unknown tool: $tool" >&2; exit 1 ;;
esac

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
curl -fsSL --retry 3 -o "$work/archive.tar.gz" "$url"
echo "$sum  $work/archive.tar.gz" | sha256sum -c - >/dev/null
mkdir -p "$destination"
tar -xzf "$work/archive.tar.gz" -C "$destination" "$tool"
