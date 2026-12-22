"""Validates the OpenAPI description and the house rules a validator does not know.

Usage: check_openapi.py
Prints one line per problem and exits 1 if there is any.
"""

import json
import pathlib
import sys

import yaml
from openapi_spec_validator import OpenAPIV31SpecValidator

ROOT = pathlib.Path(__file__).resolve().parents[2]
SPEC = ROOT / "contracts/openapi/trustgraph.v1.yaml"
COMMON = ROOT / "contracts/events/common.schema.json"
METHODS = ("get", "post", "put", "patch", "delete")
# Request bodies are closed so that a misspelled field is an error, not silently ignored.
REQUEST_SCHEMAS = ("EntityCreate", "AccountCreate", "RelationshipCreate", "TransferCreate", "TransferBatch",
                   "ReversalCreate")


def load(path=SPEC):
    return yaml.safe_load(path.read_text(encoding="utf-8"))


def resolve(spec, node):
    while isinstance(node, dict) and "$ref" in node:
        target = spec
        for part in node["$ref"].removeprefix("#/").split("/"):
            target = target[part]
        node = target
    return node


def operation_problems(spec, path, method, operation):
    name = f"{method.upper()} {path}"
    parameters = [resolve(spec, p) for p in operation.get("parameters", [])]
    if method == "post" and not any(p["name"] == "Idempotency-Key" and p.get("required") for p in parameters):
        yield f"{name}: no required Idempotency-Key header"
    if "x-required-role" not in operation:
        yield f"{name}: no x-required-role"
    for status in ("401", "403"):
        if status not in operation["responses"]:
            yield f"{name}: does not document {status}"
    for status, response in operation["responses"].items():
        if str(status)[0] not in "45":
            continue
        content = resolve(spec, response).get("content", {})
        schema = content.get("application/problem+json", {}).get("schema", {})
        if list(content) != ["application/problem+json"] or schema.get("$ref") != "#/components/schemas/Problem":
            yield f"{name}: {status} is not an application/problem+json Problem"


def problems(spec):
    structural = [f"{'/'.join(map(str, e.absolute_path))}: {e.message}"
                  for e in OpenAPIV31SpecValidator(spec).iter_errors()]
    if structural:
        return structural

    found = []
    for path, item in spec["paths"].items():
        for method in METHODS:
            if method in item:
                found.extend(operation_problems(spec, path, method, item[method]))

    schemas = spec["components"]["schemas"]
    if "traceId" not in schemas["Problem"]["required"]:
        found.append("Problem: traceId must be required")
    events = json.loads(COMMON.read_text(encoding="utf-8"))["$defs"]
    for ours, theirs in (("Amount", "amount"), ("Time", "time")):
        if schemas[ours]["pattern"] != events[theirs]["pattern"]:
            found.append(f"{ours}: pattern differs from the event contract")
    for name in REQUEST_SCHEMAS:
        if schemas[name].get("additionalProperties") is not False:
            found.append(f"{name}: request body must set additionalProperties: false")
    return found


def main():
    found = problems(load())
    for line in found:
        print(line)
    print(f"{SPEC.name}: {len(found)} problems")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())
