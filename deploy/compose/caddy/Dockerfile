# Caddy built from source. The released binary carries vulnerabilities that are fixed in Go and in its libraries
# but that no Caddy release has picked up (docs/adr/0035, decision 8). go.mod chooses every module version and
# go.sum pins their content; main.go is Caddy's own cmd/caddy/main.go, unchanged.
# To update: change go.mod (and the toolchain below), run `go mod tidy`, then tools/ci/scan-images.sh.
FROM --platform=$BUILDPLATFORM golang:1.27.5-alpine@sha256:8a75a689dd0c842764e6df05ff6d8a06fd2c2824f3668352f747bef28e6b39fa AS build
ARG TARGETOS TARGETARCH
ENV CGO_ENABLED=0 GOTOOLCHAIN=local GOFLAGS=-mod=readonly
WORKDIR /src
COPY go.mod go.sum ./
RUN go mod download && go mod verify
COPY main.go ./
# The tags are those of the official release. Symbols are kept so that govulncheck can read the binary.
RUN GOOS=$TARGETOS GOARCH=$TARGETARCH go build -trimpath -buildvcs=false -tags=nobadger,nomysql,nopgx -o /out/caddy . \
 && mkdir -p /out/data /out/config /out/srv

# Nothing but the binary and the public certificate authorities: no shell, no packages to patch. No step runs
# here, so an image for another architecture builds without emulation.
FROM scratch
COPY --from=build /etc/ssl/certs/ca-certificates.crt /etc/ssl/certs/
COPY --from=build /out/caddy /usr/bin/caddy
# A new volume takes the owner it finds.
COPY --from=build --chown=1000:1000 /out/data /data
COPY --from=build --chown=1000:1000 /out/config /config
COPY --from=build /out/srv /srv
ENV PATH=/usr/bin XDG_CONFIG_HOME=/config XDG_DATA_HOME=/data
WORKDIR /srv
USER 1000:1000
CMD ["caddy", "run", "--config", "/etc/caddy/Caddyfile", "--adapter", "caddyfile"]
