# Vulnerabilities in the Caddy image

Recorded 23 December 2026 with Trivy 0.77.0 and govulncheck 1.11.0, against the vulnerability data of that day. Scans age: a clean result says nothing about advisories published later.

## The eight findings

In the official `caddy:2.11` image (Caddy v2.11.9, built with Go 1.27.3). All were rated high and had a fix. They are seven distinct CVEs: one appears in two components.

"Reachable" is govulncheck's finding for that binary: **called** means a path exists from `main` to the vulnerable code, **imported** means the package is linked but no path was found. The last column is judged from Caddy's source and our [Caddyfile](../../deploy/compose/Caddyfile); it is reasoning, not a test.

| CVE | Component | Had | Fixed in | Now | Reachable | Precondition in this deployment |
|---|---|---|---|---|---|---|
| CVE-2026-116591 (GHSA-fpmh-frq8-7rj8) | `klauspost/compress`, zstd | 1.20.1 | 1.20.2 | 1.20.2 | called | decoding hostile zstd input. **Not met:** no zstd decoder is created in Caddy's code; it only compresses, and compression is not configured |
| CVE-2026-78661 (GO-2026-6860) | `golang.org/x/net/html` | 0.60.0 | 0.62.0 | 0.65.0 | imported | parsing hostile HTML. **Not met:** the only importer is command-line help rendering |
| CVE-2026-97044 (GO-2026-7051) | `golang.org/x/net/idna` | 0.60.0 | 0.64.0 | 0.65.0 | called | converting a long invalid host name of the client's choosing. **Not met:** only requests naming `localhost` are passed on, to fixed upstream names |
| CVE-2026-97044 (GO-2026-7051) | Go `net/http` | 1.27.3 | 1.27.5 | 1.27.5 | called | as above |
| CVE-2026-97048 (GO-2026-7037) | Go media type parsing | 1.27.3 | 1.27.5 | 1.27.5 | called | parsing forms, multipart bodies, or forwarding with Go's `ReverseProxy`. **Not met:** Caddy has its own proxy and its code parses no forms |
| CVE-2026-97049 (GO-2026-7039) | Go `mime/multipart` | 1.27.3 | 1.27.5 | 1.27.5 | called | parsing hostile multipart bodies. **Not met:** as above |
| CVE-2026-97050 (GO-2026-7038) | Go `encoding/json` | 1.27.3 | 1.27.5 | 1.27.5 | called | decoding hostile JSON. **Not met:** the admin API is off, no ACME server is configured, and proxied bodies are not decoded |
| CVE-2026-97053 (GO-2026-7049) | Go `net/http` | 1.27.3 | 1.27.5 | 1.27.5 | called | an `https://` outbound proxy. **Not met:** none is set in the Compose file or the Caddyfile |

"Not met" is about this configuration. A public deployment with other Caddy features would need the judgement again, which is why the findings were fixed and not accepted.

## A ninth that the gate did not show

The scan fails on findings **that have a fix**. Without that filter the same binary also had **CVE-2026-116587** (GHSA-mgcc-cww5-fp2q, high): denial of service in `go-jose/v3` 3.0.5 when parsing RSA keys, with no fixed v3 release. Earlier reports of this phase counted eight and did not mention it. It was linked through `go.step.sm/crypto`, which newer releases move to `go-jose/v4`.

## Is a newer Go enough?

No. The same module versions built with Go 1.27.5 still had three of the eight (116591, 78661 and 97044 in `x/net`), which come from libraries.

## What fixed them

`deploy/compose/caddy/` builds Caddy v2.11.9 from source (its `main.go` is Caddy's own, under the [Apache licence](../../deploy/compose/caddy/LICENSE) beside it) ([ADR 0035](../adr/0035-phase-1-baseline-changes.md), decision 8).

| Component | Official | Ours | Why |
|---|---|---|---|
| Go | 1.27.3 | 1.27.5 | five of the eight |
| `golang.org/x/net` | 0.60.0 | 0.65.0 | two; the smallstep releases below require 0.65 |
| `klauspost/compress` | 1.20.1 | 1.20.2 | one |
| `smallstep/certificates`, `go.step.sm/crypto` | 0.30.2, 0.91.0 | 0.31.0, 0.96.1 | removes `go-jose/v3` |
| OpenTelemetry | 1.46.0 | 1.47.0 | two medium advisories |
| `go-chi/chi` | 5.4.0 | 5.5.0 | one advisory in a package that is not used |

Those upgrades carry others with them: of 147 linked modules, 39 changed version, `go-jose/v3` is gone and `smallstep/android-attestation` is new. The full list is `deploy/compose/caddy/go.mod`.

## Verification

| Check | Official binary | Ours |
|---|---|---|
| Trivy, every severity, with or without a fix | 19 findings (9 high, 9 medium, 1 unrated) | 0 (amd64 and arm64) |
| govulncheck, binary mode | 18 vulnerabilities | none |
| govulncheck, source mode | 14 called | none |
| Caddy's own tests (`go test github.com/caddyserver/caddy/v2/...`) | 30 packages pass, `TestACMEServerWithDefaults` fails | the same |
| Built twice without cache | | identical binary |
| End-to-end checks, `tls internal` included | | 54 of 54 |
| Certificate authority made by the official image | | kept and used |

The failing test is Caddy's ACME server test; it fails the same way with the module versions Caddy ships, in this container. The ACME server is not configured here.

arm64 was built and scanned on an amd64 machine and **never run**.

## What keeps it fixed

`tools/ci/scan-images.sh`, run by the `images` CI job, fails on:

- a high or critical Trivy finding with a fix, in any image we build;
- any vulnerability govulncheck reaches in this binary, **with or without a fix**;
- an image of ours that runs as root.

It also lists high and critical findings without a fix. Nothing updates `go.mod` by itself, and the job runs only on pushes and pull requests. Return to the official image once a Caddy release passes the same checks.

## Still open elsewhere

None in the Caddy image. The upstream images are not clean: see [deployment blockers](threat-model.md#blocking-public-deployment).
