"""Fails when the API description or a published event schema changed other than by addition.

Usage: check_compatibility.py <base commit or ref>

It is deliberately strict: whatever it does not know to be an addition is reported, including a change that
only loosens a request. It understands the constructs Trust Graph uses (paths, parameters, bodies,
responses, object and array schemas). It does not reason about oneOf or other combinations, so any change
inside one is reported, and it does not follow a schema that refers to itself.
"""

import json
import pathlib
import subprocess
import sys

import yaml

ROOT = pathlib.Path(__file__).resolve().parents[2]
OPENAPI = "contracts/openapi/trustgraph.v1.yaml"
EVENTS = "contracts/events"
METHODS = ("get", "post", "put", "patch", "delete", "head", "options", "trace")
ANNOTATIONS = ("description", "summary", "title", "examples", "example", "$comment")
NAMED = ("properties", "$defs")  # maps whose keys are names, not keywords


def without_annotations(node):
    if isinstance(node, list):
        return [without_annotations(item) for item in node]
    if not isinstance(node, dict):
        return node
    kept = {}
    for key, value in node.items():
        if key in NAMED and isinstance(value, dict):
            kept[key] = {name: without_annotations(item) for name, item in value.items()}
        elif key not in ANNOTATIONS:
            kept[key] = without_annotations(value)
    return kept


def resolve(spec, node):
    if isinstance(node, list):
        return [resolve(spec, item) for item in node]
    if not isinstance(node, dict):
        return node
    if "$ref" in node:
        target = spec
        for part in node["$ref"].removeprefix("#/").split("/"):
            target = target[part]
        return resolve(spec, {**target, **{key: value for key, value in node.items() if key != "$ref"}})
    return {key: resolve(spec, value) for key, value in node.items()}


def schema_breaks(old, new, where, request):
    """A request may gain optional properties; a response may gain properties and promises."""
    if old == new:
        return
    if not isinstance(old, dict) or not isinstance(new, dict):
        yield f"{where}: changed"
        return

    def keywords(schema):
        return {key: value for key, value in schema.items() if key not in ("properties", "required", "items")}

    if keywords(old) != keywords(new):
        yield f"{where}: type or limits changed"
    old_required, new_required = set(old.get("required", [])), set(new.get("required", []))
    if request and new_required - old_required:
        yield f"{where}: newly required: {', '.join(sorted(new_required - old_required))}"
    if not request and old_required - new_required:
        yield f"{where}: no longer promised: {', '.join(sorted(old_required - new_required))}"
    for name, item in old.get("properties", {}).items():
        if name not in new.get("properties", {}):
            yield f"{where}.{name}: removed"
        else:
            yield from schema_breaks(item, new["properties"][name], f"{where}.{name}", request)
    if ("items" in old) != ("items" in new):
        yield f"{where}: items changed"
    elif "items" in old:
        yield from schema_breaks(old["items"], new["items"], f"{where}[]", request)


def content_breaks(old, new, where, request):
    for media_type, body in old.get("content", {}).items():
        if media_type not in new.get("content", {}):
            yield f"{where}: {media_type} removed"
        else:
            yield from schema_breaks(body.get("schema"), new["content"][media_type].get("schema"), where, request)


def operation_breaks(old, new, old_security, new_security, name):
    for key in ("operationId", "x-required-role", "x-also-allowed-for-own-records"):
        if old.get(key) != new.get(key):
            yield f"{name}: {key} changed"
    if any(requirement not in new_security for requirement in old_security) or (new_security and not old_security):
        yield f"{name}: security changed"

    old_parameters = {(p["name"], p["in"]): p for p in old.get("parameters", [])}
    new_parameters = {(p["name"], p["in"]): p for p in new.get("parameters", [])}
    for key, parameter in old_parameters.items():
        if new_parameters.get(key) != parameter:
            yield f"{name}: parameter {key[0]} removed or changed"
    for key, parameter in new_parameters.items():
        if key not in old_parameters and parameter.get("required"):
            yield f"{name}: new required parameter {key[0]}"

    old_body, new_body = old.get("requestBody"), new.get("requestBody")
    if old_body is not None and new_body is None:
        yield f"{name}: request body removed"
    elif new_body is not None:
        if new_body.get("required") and not (old_body or {}).get("required"):
            yield f"{name}: request body now required"
        if old_body is not None:
            yield from content_breaks(old_body, new_body, f"{name} request", request=True)

    for status, response in old.get("responses", {}).items():
        replacement = new.get("responses", {}).get(status)
        if replacement is None:
            yield f"{name}: response {status} removed"
            continue
        for header, value in response.get("headers", {}).items():
            if replacement.get("headers", {}).get(header) != value:
                yield f"{name}: header {header} of {status} removed or changed"
        yield from content_breaks(response, replacement, f"{name} {status}", request=False)


def openapi_breaks(old_spec, new_spec):
    def parts(spec):
        paths = without_annotations(resolve(spec, spec.get("paths", {})))
        schemes = without_annotations(spec.get("components", {}).get("securitySchemes", {}))
        return paths, schemes, spec.get("security", [])

    old_paths, old_schemes, old_default = parts(old_spec)
    new_paths, new_schemes, new_default = parts(new_spec)
    found = [f"security scheme {name} removed or changed"
             for name, scheme in old_schemes.items() if new_schemes.get(name) != scheme]
    for path, item in old_paths.items():
        replacement = new_paths.get(path)
        if replacement is None:
            found.append(f"{path}: removed")
            continue
        for key, value in item.items():
            name = f"{key.upper()} {path}"
            if key not in METHODS:
                if replacement.get(key) != value:
                    found.append(f"{path}: {key} changed")
            elif key not in replacement:
                found.append(f"{name}: removed")
            else:
                new = replacement[key]
                found.extend(operation_breaks(
                    value, new, value.get("security", old_default), new.get("security", new_default), name))
    return found


def envelope_without_new_types(old, new):
    """The envelope may learn new event types, each with its own rule. Returns it as it was before them."""
    old_types, new_types = old["properties"]["type"]["enum"], new.get("properties", {}).get("type", {}).get("enum")
    if new_types is None or not set(old_types) <= set(new_types):
        return new
    added_types = set(new_types) - set(old_types)
    added_rules = [rule for rule in new.get("allOf", []) if rule not in old["allOf"]]
    if any(rule.get("if", {}).get("properties", {}).get("type", {}).get("const") not in added_types
           for rule in added_rules) or any(rule not in new.get("allOf", []) for rule in old["allOf"]):
        return new
    trimmed = json.loads(json.dumps(new))
    trimmed["properties"]["type"]["enum"] = old_types
    trimmed["allOf"] = old["allOf"]
    return trimmed


def event_breaks(old_files, new_files):
    found = []
    for name, schema in old_files.items():
        if name not in new_files:
            found.append(f"{name}: removed")
            continue
        old, new = without_annotations(schema), without_annotations(new_files[name])
        if name == "envelope.schema.json":
            new = envelope_without_new_types(old, new)
        if old != new:
            found.append(f"{name}: a published schema changed. Add a new event type or version instead.")
    return found


def git(*arguments):
    return subprocess.run(["git", "-C", str(ROOT), *arguments], check=True, capture_output=True,
                          encoding="utf-8").stdout


def main(arguments):
    if len(arguments) != 1:
        print("usage: check_compatibility.py <base commit or ref>", file=sys.stderr)
        return 2
    try:
        base = git("rev-parse", "--verify", "--quiet", f"{arguments[0]}^{{commit}}").strip()
    except subprocess.CalledProcessError:
        print(f"ERROR: {arguments[0]} is not a commit in this repository", file=sys.stderr)
        return 1
    published = git("ls-tree", "-r", "--name-only", base, "--", OPENAPI, EVENTS).splitlines()
    if OPENAPI not in published:
        print(f"SKIPPED: {arguments[0]} holds no API description yet, so there is nothing to compare with")
        return 0

    found = openapi_breaks(yaml.safe_load(git("show", f"{base}:{OPENAPI}")),
                           yaml.safe_load((ROOT / OPENAPI).read_text(encoding="utf-8")))
    old_events = {pathlib.PurePosixPath(path).name: json.loads(git("show", f"{base}:{path}"))
                  for path in published if path.endswith(".schema.json")}
    new_events = {path.name: json.loads(path.read_text(encoding="utf-8"))
                  for path in (ROOT / EVENTS).glob("*.schema.json")}
    found += event_breaks(old_events, new_events)

    for line in found:
        print(line)
    print(f"{len(found)} incompatible changes since {arguments[0]}")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
