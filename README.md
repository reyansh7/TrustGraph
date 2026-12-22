# Trust Graph

A platform for exploring relationships between financial and Ethereum transfers: a temporal graph engine in C++, a .NET backend, evidence-backed risk indicators and tamper-evident records.

**Status:** Phase 0 (contracts and setup). There is no product code yet.

## Get started

You need Docker (with WSL integration on Windows) and either VS Code with the Dev Containers extension or plain Docker.

Clone inside your Linux filesystem, not under `/mnt/c`:

```bash
git clone https://github.com/reyansh7/TrustGraph.git ~/dev/TrustGraph
cd ~/dev/TrustGraph
```

Then open the folder in VS Code and choose **Reopen in Container**, or build and check it by hand:

```bash
docker build -f .devcontainer/Dockerfile -t trustgraph-dev .
docker run --rm -v "$PWD":/workspace -w /workspace trustgraph-dev \
  bash -c 'bash tools/dev/check-env.sh && bash tools/dev/tests/test_check_env.sh'
```

Every line should start with `ok` or `pass`.

## Documents

- [Architecture v1.2](docs/architecture/trust-graph-v1.2.md)
- [Decision records](docs/adr/README.md)
- [Phase 0 plan](docs/phases/phase-0-plan.md)
- [Milestone notes](docs/phases/milestones/)

## Licence

[Apache-2.0](LICENSE)
