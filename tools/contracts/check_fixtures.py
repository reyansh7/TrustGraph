"""Checks fixtures against the event schemas and the rules a schema cannot express.

Usage: check_fixtures.py <directory>
Prints "file: CODE: detail" for each problem and exits 1 if there is any, or if
the directory holds no fixtures. It does not execute queries: expected answers are
executed by the reference graph and the engine from Phase 2.
"""

import datetime
import json
import pathlib
import re
import sys
import uuid
from collections import namedtuple

from jsonschema import Draft202012Validator
from referencing import Registry, Resource

ROOT = pathlib.Path(__file__).resolve().parents[2]
EVENT_SCHEMAS = ROOT / "contracts/events"
FIXTURE_SCHEMA = ROOT / "contracts/fixtures/fixture.schema.json"

CODES = (
    "SCHEMA", "AMOUNT_FORMAT", "AMOUNT_RANGE", "TIME_FORMAT", "TIME_PRECISION",
    "UNKNOWN_TYPE", "UNKNOWN_SCHEMA_VERSION", "VERSION_GAP",
    "LEDGER_AMOUNT_ZERO", "LEDGER_SELF_TRANSFER", "REVERSAL_INVALID",
    "CHAIN_ID_MISMATCH", "ID_CONFLICT", "DOUBLE_OPEN", "RETRACT_NOT_OPEN",
    "BATCH_CONFLICT", "BLOCK_CONFLICT", "BLOCK_TIME_ORDER", "UNKNOWN_ID",
)

MAX_AMOUNT = 2**256 - 1
CHAIN_NAMESPACE = uuid.uuid5(uuid.NAMESPACE_URL, "urn:trustgraph:chain:v1")

Problem = namedtuple("Problem", "code detail")


def load_schemas():
    resources = []
    for path in sorted(EVENT_SCHEMAS.glob("*.schema.json")):
        schema = json.loads(path.read_text(encoding="utf-8"))
        Draft202012Validator.check_schema(schema)
        resources.append((schema["$id"], Resource.from_contents(schema)))
    registry = Registry().with_resources(resources)
    envelope = registry.get_or_retrieve("urn:trustgraph:events:envelope").value.contents
    fixture = json.loads(FIXTURE_SCHEMA.read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(fixture)
    return Draft202012Validator(envelope, registry=registry), Draft202012Validator(fixture)


def _unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate key {key!r}")
        result[key] = value
    return result


def _refuse_constant(name):
    raise ValueError(f"{name} is not JSON")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"),
                      object_pairs_hook=_unique_keys, parse_constant=_refuse_constant)


def classify(error):
    """Turns a schema error on an event into the code a producer would be told."""
    path = list(error.absolute_path)
    if path == ["type"]:
        return "UNKNOWN_TYPE"
    if path == ["schemaVersion"]:
        return "UNKNOWN_SCHEMA_VERSION"
    if path and path[-1] == "amountBaseUnits":
        return "AMOUNT_FORMAT"
    if path and path[-1] in ("occurredAt", "recordedAt"):
        too_fine = isinstance(error.instance, str) and re.search(r"\.[0-9]{7,}", error.instance)
        return "TIME_PRECISION" if too_fine else "TIME_FORMAT"
    return "SCHEMA"


class Invalid(Exception):
    def __init__(self, code, detail):
        super().__init__(detail)
        self.problem = Problem(code, detail)


def parse_time(text):
    try:
        return datetime.datetime.fromisoformat(text)
    except ValueError as error:
        raise Invalid("TIME_FORMAT", f"{text}: {error}") from error


class History:
    """What the events so far have recorded, enough to reject an impossible next one."""

    def __init__(self):
        self.versions = {}
        self.transfers = {}  # id -> comparable content
        self.open = {}       # id -> stream of its open interval
        self.reversed = set()
        self.reversals = set()

    def apply(self, event):
        stream, version = event["streamId"], event["streamVersion"]
        expected = self.versions.get(stream, 0) + 1
        if version != expected:
            raise Invalid("VERSION_GAP", f"{stream} expected version {expected}, got {version}")
        self.versions[stream] = version
        parse_time(event["recordedAt"])
        payload = event["payload"]
        if event["type"] == "TransferRecorded":
            self.add_ledger(payload)
        elif event["type"] == "TransfersImported":
            for transfer in payload["transfers"]:
                self.add_ledger(transfer)
        elif event["type"] == "TransferReversed":
            self.reverse(payload)
        elif event["type"] == "ChainSegmentApplied":
            self.apply_segment(stream, payload)

    def add_ledger(self, transfer):
        identifier = transfer["transferId"]
        if int(transfer["amountBaseUnits"]) == 0:
            raise Invalid("LEDGER_AMOUNT_ZERO", identifier)
        if transfer["sourceAccountId"] == transfer["destinationAccountId"]:
            raise Invalid("LEDGER_SELF_TRANSFER", identifier)
        self.add("ledger", transfer)

    def add(self, stream, transfer):
        identifier = transfer["transferId"]
        if int(transfer["amountBaseUnits"]) > MAX_AMOUNT:
            raise Invalid("AMOUNT_RANGE", identifier)
        content = {key: value for key, value in transfer.items() if key != "reversesTransferId"}
        content["occurredAt"] = parse_time(transfer["occurredAt"])
        if self.transfers.get(identifier, content) != content:
            raise Invalid("ID_CONFLICT", f"{identifier} was recorded before with other content")
        if identifier in self.open:
            raise Invalid("DOUBLE_OPEN", identifier)
        self.transfers[identifier] = content
        self.open[identifier] = stream

    def reverse(self, transfer):
        target = transfer["reversesTransferId"]
        original = self.transfers.get(target)
        mirrors = original is not None and (
            transfer["assetId"] == original["assetId"]
            and transfer["amountBaseUnits"] == original["amountBaseUnits"]
            and transfer["sourceAccountId"] == original["destinationAccountId"]
            and transfer["destinationAccountId"] == original["sourceAccountId"])
        if not mirrors or self.open.get(target) != "ledger" or target in self.reversed or target in self.reversals:
            raise Invalid("REVERSAL_INVALID", f"{transfer['transferId']} cannot reverse {target}")
        self.add_ledger(transfer)
        self.reversed.add(target)
        self.reversals.add(transfer["transferId"])

    def apply_segment(self, stream, payload):
        both = set(payload["retracted"]) & {t["transferId"] for t in payload["added"]}
        if both:
            raise Invalid("BATCH_CONFLICT", f"retracted and added in one segment: {sorted(both)}")
        for identifier in payload["retracted"]:
            if self.open.get(identifier) != stream:
                raise Invalid("RETRACT_NOT_OPEN", identifier)
            del self.open[identifier]
        for transfer in payload["added"]:
            self.check_chain_identity(stream, transfer)
            self.add(stream, transfer)
        self.check_blocks(stream)

    def check_chain_identity(self, stream, transfer):
        chain = transfer["chain"]
        if stream != f"chain:{chain['chainId']}":
            raise Invalid("CHAIN_ID_MISMATCH", f"chain {chain['chainId']} on stream {stream}")
        name = f"eip155:{chain['chainId']}:{chain['blockHash']}:{chain['logIndex']}"
        expected = str(uuid.uuid5(CHAIN_NAMESPACE, name))
        if transfer["transferId"] != expected:
            raise Invalid("CHAIN_ID_MISMATCH", f"{transfer['transferId']} should be {expected}")

    def check_blocks(self, stream):
        blocks = {}
        for identifier, where in self.open.items():
            if where == stream:
                content = self.transfers[identifier]
                blocks.setdefault(int(content["chain"]["blockNumber"]), []).append(content)
        previous = None
        for number in sorted(blocks):
            if len({c["chain"]["blockHash"] for c in blocks[number]}) > 1:
                raise Invalid("BLOCK_CONFLICT", f"two visible blocks at height {number}")
            times = {c["occurredAt"] for c in blocks[number]}
            if len(times) > 1:
                raise Invalid("BLOCK_TIME_ORDER", f"block {number} has more than one time")
            time = times.pop()
            if previous is not None and time < previous:
                raise Invalid("BLOCK_TIME_ORDER", f"block {number} is earlier than the block before it")
            previous = time


def expected_ids(expect):
    """The account and transfer IDs an expectation names."""
    accounts, transfers = set(), set()
    accounts.update(node["id"] for node in expect.get("nodes", []))
    accounts.update(member for component in expect.get("components", []) for member in component)
    transfers.update(expect.get("edges", []))
    transfers.update(expect.get("path") or [])
    transfers.update(step for cycle in expect.get("cycles", []) for step in cycle)
    transfers.update(expect.get("amounts", {}))
    transfers.update(expect.get("marks", {}))
    return accounts, transfers


def check_document(document, envelope_validator, fixture_validator):
    structure = [Problem("SCHEMA", f"{e.json_path}: {e.message}") for e in fixture_validator.iter_errors(document)]
    if structure:
        return structure

    problems = []
    for index, event in enumerate(document["events"]):
        for error in envelope_validator.iter_errors(event):
            problems.append(Problem(classify(error), f"event {index} {error.json_path}: {error.message}"))
    if problems:
        return problems

    history = History()
    for index, event in enumerate(document["events"]):
        try:
            history.apply(event)
        except Invalid as invalid:
            return [Problem(invalid.problem.code, f"event {index}: {invalid.problem.detail}")]

    known_transfers = set(history.transfers)
    known_accounts = {t[key] for t in history.transfers.values()
                      for key in ("sourceAccountId", "destinationAccountId")}
    for index, query in enumerate(document["queries"]):
        accounts, transfers = expected_ids(query["expect"])
        # A seed the graph has never seen is still returned; the legend declares such an account.
        declared = {seed for seed in query.get("seeds", []) if seed in document.get("legend", {})}
        for identifier in sorted((accounts - known_accounts - declared) | (transfers - known_transfers)):
            problems.append(Problem("UNKNOWN_ID", f"query {index} expects {identifier}"))
    return problems


def check_file(path, validators=None):
    envelope_validator, fixture_validator = validators or load_schemas()
    try:
        document = read_json(pathlib.Path(path))
    except (ValueError, RecursionError) as error:
        return [Problem("SCHEMA", f"not readable as JSON: {error}")]
    return check_document(document, envelope_validator, fixture_validator)


def main(arguments):
    if len(arguments) != 1:
        print("usage: check_fixtures.py <directory>")
        return 2
    files = sorted(pathlib.Path(arguments[0]).glob("*.json"))
    validators = load_schemas()
    errors = 0
    for path in files:
        for problem in check_file(path, validators):
            print(f"{path.name}: {problem.code}: {problem.detail}")
            errors += 1
    print(f"{len(files)} fixtures, {errors} errors")
    return 0 if files and not errors else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
