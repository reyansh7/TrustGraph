# Toolchain for Trust Graph.
# The base is Ubuntu 24.04 (noble), the same as the .NET 10 runtime images, so a
# native library built here also loads in production.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e

# Set by BuildKit: amd64 or arm64.
ARG TARGETARCH
ARG BUF_VERSION=1.76.0

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      build-essential ca-certificates clang clang-format cmake curl g++ gdb git ninja-build python3 python3-venv \
 && rm -rf /var/lib/apt/lists/*

# Buf is downloaded from its GitHub release and checked against a pinned checksum.
RUN set -eu; \
    case "$TARGETARCH" in \
      amd64) asset=buf-Linux-x86_64;  sum=a5207dc47826c273d84ce310b803e802c44d5de7d00e999ab3f240905696a0b8 ;; \
      arm64) asset=buf-Linux-aarch64; sum=fdb1d5ab6aedbc5b87974e6266ac45c34335fc68675682809871185d0df8ed49 ;; \
      *) echo "unsupported architecture: $TARGETARCH" >&2; exit 1 ;; \
    esac; \
    curl -fsSLo /usr/local/bin/buf "https://github.com/bufbuild/buf/releases/download/v${BUF_VERSION}/${asset}"; \
    echo "${sum}  /usr/local/bin/buf" | sha256sum -c -; \
    chmod +x /usr/local/bin/buf

# Ubuntu 24.04 refuses system-wide pip installs, so Python tools live in a virtual environment.
COPY tools/contracts/requirements.txt /tmp/requirements.txt
RUN python3 -m venv /opt/tg-venv \
 && /opt/tg-venv/bin/pip install --no-cache-dir -r /tmp/requirements.txt \
 && rm /tmp/requirements.txt
ENV PATH="/opt/tg-venv/bin:${PATH}"

# "ubuntu" (UID 1000) ships with the base image. Running as it keeps files in the
# mounted repository owned by your own user instead of root.
USER ubuntu
