# Trust Graph

A platform for exploring relationships between financial and Ethereum transfers: a temporal graph engine in C++, a .NET backend, evidence-backed risk indicators and tamper-evident records.

**Status:** Phase 0 (contracts and setup) is written and awaiting review. There is no product code yet. See the [Phase 0 report](docs/phases/phase-0-report.md).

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

## Checks

Inside the container:

```bash
bash tools/dev/check-env.sh && bash tools/dev/tests/test_check_env.sh   # toolchain
python -B -m unittest discover -s tools/contracts/tests                 # contract tests
python -B tools/contracts/check_fixtures.py contracts/fixtures/graph    # fixtures
python -B tools/contracts/check_openapi.py                              # REST contract
bash engine/tests/abi_check/compile.sh                                  # engine header, as C and C++
buf lint contracts/proto && buf build contracts/proto                   # gRPC contract
```

From the host, because it starts a database:

```bash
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

[Apache-2.0](LICENSE)
