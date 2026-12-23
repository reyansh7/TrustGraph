# Trust Graph

A platform for exploring relationships between financial and Ethereum transfers: a temporal graph engine in C++, a .NET backend, evidence-backed risk indicators and tamper-evident records.

**Status:** Phase 1 (walking skeleton and security baseline) is built and verified locally on amd64; acceptance is pending ([report](docs/phases/phase-1-report.md)). Phase 0 has [open items](docs/phases/phase-0-outstanding.md).

## Get started

You need Docker (with WSL integration on Windows) and either VS Code with the Dev Containers extension or plain Docker.

Clone inside your Linux filesystem, not under `/mnt/c`:

```bash
git clone https://github.com/reyansh7/TrustGraph.git ~/dev/TrustGraph
cd ~/dev/TrustGraph
docker build -f .devcontainer/Dockerfile -t trustgraph-dev .
```

Then open the folder in VS Code and choose **Reopen in Container**, or open a shell by hand:

```bash
docker run --rm -it -v "$PWD":/workspace -w /workspace trustgraph-dev bash
```

## Run it

From the clone, on the host:

```bash
deploy/compose/init-secrets.sh                                  # once: writes deploy/compose/secrets (ignored by git)
docker compose -f deploy/compose/compose.yml up -d --build --wait
python3 tools/e2e/e2e.py                                        # sign-in, authorisation, idempotency, native call
python3 tools/e2e/e2e.py --failures                             # also stops services and adds a faulty worker
docker compose -f deploy/compose/compose.yml down               # add --volumes to delete the data
```

The API is at `https://localhost:8443` and Keycloak's sign-in pages at `https://localhost:8444`, both with certificates from a local authority that your browser will not trust. Keycloak's administration is not published. **Do not expose this stack to a public network**: the database and identity provider images have [known vulnerabilities](docs/threat-model/threat-model.md#blocking-public-deployment). The users are `ingrid` (ingest and analyst) and `rana` (analyst); their passwords are in `deploy/compose/secrets`. The realm is imported only into an empty database, so new secrets need `down --volumes`. The realm file is written together with the secrets: after `realm.template.json` changes, delete `deploy/compose/secrets`, run `init-secrets.sh` again and recreate the volumes.

## Checks

Inside the container:

```bash
bash tools/dev/check-env.sh && bash tools/dev/tests/test_check_env.sh   # toolchain
python -B -m unittest discover -s tools/contracts/tests                 # contract tests
python -B tools/contracts/check_fixtures.py contracts/fixtures/graph    # fixtures
python -B tools/contracts/check_openapi.py                              # REST contract
bash engine/tests/abi_check/compile.sh                                  # engine header, as C and C++
(cd engine && cmake --preset gcc && cmake --build --preset gcc && ctest --preset gcc)  # engine; also clang, asan
buf lint contracts/proto && buf build contracts/proto                   # gRPC contract
```

From the host, because these start a database:

```bash
docker compose -f deploy/compose/backend-test.yml run --rm --build tests   # engine library, .NET build and tests
docker compose -f deploy/compose/contracts-test.yml run --rm sql-tests
docker compose -f deploy/compose/contracts-test.yml down
```

CI runs these, plus a secret scan, a workflow lint and a protobuf compatibility check.

## Documents

| Read | For |
|---|---|
| [Architecture v1.2](docs/architecture/trust-graph-v1.2.md) | the whole system (frozen baseline) |
| [Phase 0 plan](docs/phases/phase-0-plan.md) | what this phase set out to do |
| [Graph semantics](docs/architecture/graph-semantics.md) | what every query means |
| [Data representation](docs/architecture/data-representation.md) | IDs, money, time, hashes, idempotency |
| [Processing states](docs/architecture/processing.md) | how a write becomes an alert |
| [Threat model](docs/threat-model/threat-model.md) | what can go wrong and what stops it |
| [Decision records](docs/adr/README.md) | why each choice was made |
| [Contracts](contracts/) | events, REST, gRPC, engine ABI, database, fixtures |
| [Milestone notes](docs/phases/milestones/) | what was built, the concepts and how to test it |

## Licence

**All rights reserved. This is not open source.** The repository is public so that the work can be seen. You may read it, and fork it on GitHub as [GitHub's terms](https://docs.github.com/en/site-policy/github-terms/github-terms-of-service) allow. Running, copying, changing, sharing or reusing any of it needs prior written permission from the copyright holders. Material owned by others, such as code copied from other projects, keeps its own licence. See [LICENSE](LICENSE) and [ADR 0036](docs/adr/0036-proprietary-licence.md).

The commands in this file are for the developers and for people who have that permission.

Versions published earlier under Apache-2.0, up to commit `126d746`, keep that licence.
