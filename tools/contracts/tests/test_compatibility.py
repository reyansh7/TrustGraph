"""A published API or event schema may only be added to."""

import copy
import json
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/contracts"))

import yaml  # noqa: E402

PROBLEM = {"$ref": "#/components/schemas/Problem"}
BASE = {
    "openapi": "3.1.0",
    "security": [{"token": []}],
    "paths": {
        "/things": {
            "post": {
                "operationId": "createThing",
                "x-required-role": "ingest",
                "parameters": [{"name": "Key", "in": "header", "required": True, "schema": {"type": "string"}}],
                "requestBody": {"required": True, "content": {"application/json": {
                    "schema": {"$ref": "#/components/schemas/ThingCreate"}}}},
                "responses": {
                    "201": {"description": "Created.", "content": {"application/json": {
                        "schema": {"$ref": "#/components/schemas/Thing"}}}},
                    "400": {"description": "Bad.", "content": {"application/problem+json": {"schema": PROBLEM}}},
                },
            }
        }
    },
    "components": {
        "securitySchemes": {"token": {"type": "http", "scheme": "bearer"}},
        "schemas": {
            "ThingCreate": {
                "type": "object", "additionalProperties": False, "required": ["name"],
                "properties": {"name": {"type": "string", "maxLength": 200},
                               "kind": {"type": "string", "enum": ["a", "b"]}},
            },
            "Thing": {"type": "object", "required": ["id"],
                      "properties": {"id": {"type": "string"}, "note": {"type": "string"},
                                     "description": {"type": "string"}}},
            "Problem": {"type": "object", "required": ["type"], "properties": {"type": {"type": "string"}}},
        },
    },
}


def post(spec):
    return spec["paths"]["/things"]["post"]


def schema(spec, name):
    return spec["components"]["schemas"][name]


class OpenApiCompatibility(unittest.TestCase):
    def breaks(self, change):
        import check_compatibility

        changed = copy.deepcopy(BASE)
        change(changed)
        return check_compatibility.openapi_breaks(BASE, changed)

    def test_an_unchanged_description_has_no_breaks(self):
        self.assertEqual([], self.breaks(lambda spec: None))

    def test_additions_are_allowed(self):
        additions = {
            "path": lambda s: s["paths"].update({"/other": {"get": {"responses": {}}}}),
            "method": lambda s: s["paths"]["/things"].update({"get": {"responses": {}}}),
            "status": lambda s: post(s)["responses"].update({"503": {"description": "Later."}}),
            "optional parameter": lambda s: post(s)["parameters"].append({"name": "Trace", "in": "header"}),
            "optional request property": lambda s: schema(s, "ThingCreate")["properties"].update(
                {"colour": {"type": "string"}}),
            "response property": lambda s: schema(s, "Thing")["properties"].update({"at": {"type": "string"}}),
            "response property becomes required": lambda s: schema(s, "Thing")["required"].append("note"),
            "description": lambda s: post(s).update({"description": "Words.", "summary": "Short."}),
            "new component": lambda s: s["components"]["schemas"].update({"New": {"type": "string"}}),
        }
        for name, change in additions.items():
            with self.subTest(name):
                self.assertEqual([], self.breaks(change))

    def test_breaking_changes_are_reported(self):
        changes = {
            "path removed": lambda s: s["paths"].clear(),
            "method removed": lambda s: s["paths"]["/things"].clear(),
            "status removed": lambda s: post(s)["responses"].pop("400"),
            "role changed": lambda s: post(s).update({"x-required-role": "admin"}),
            "security narrowed": lambda s: post(s).update({"security": [{"cookie": []}]}),
            "security scheme changed": lambda s: s["components"]["securitySchemes"]["token"].update(
                {"scheme": "basic"}),
            "operation renamed": lambda s: post(s).update({"operationId": "makeThing"}),
            "parameter removed": lambda s: post(s)["parameters"].clear(),
            "parameter narrowed": lambda s: post(s)["parameters"][0]["schema"].update({"maxLength": 5}),
            "new required parameter": lambda s: post(s)["parameters"].append(
                {"name": "Trace", "in": "header", "required": True}),
            "request body no longer accepted": lambda s: post(s).pop("requestBody"),
            "request property removed": lambda s: schema(s, "ThingCreate")["properties"].pop("kind"),
            "request property now required": lambda s: schema(s, "ThingCreate")["required"].append("kind"),
            "request limit tightened": lambda s: schema(s, "ThingCreate")["properties"]["name"].update(
                {"maxLength": 10}),
            "request limit added": lambda s: schema(s, "ThingCreate")["properties"]["name"].update({"minLength": 5}),
            "request value removed": lambda s: schema(s, "ThingCreate")["properties"]["kind"]["enum"].remove("b"),
            "response property removed": lambda s: schema(s, "Thing")["properties"].pop("note"),
            "property named like an annotation removed": lambda s: schema(s, "Thing")["properties"].pop("description"),
            "response property no longer required": lambda s: schema(s, "Thing")["required"].remove("id"),
            "response type changed": lambda s: schema(s, "Thing")["properties"]["id"].update({"type": "integer"}),
            "problem media type changed": lambda s: post(s)["responses"]["400"].update(
                {"content": {"application/json": {"schema": PROBLEM}}}),
        }
        for name, change in changes.items():
            with self.subTest(name):
                self.assertNotEqual([], self.breaks(change))

    def test_adding_a_first_request_body_is_allowed_only_if_optional(self):
        import check_compatibility

        old = copy.deepcopy(BASE)
        del post(old)["requestBody"]
        self.assertNotEqual([], check_compatibility.openapi_breaks(old, BASE))
        optional = copy.deepcopy(BASE)
        post(optional)["requestBody"]["required"] = False
        self.assertEqual([], check_compatibility.openapi_breaks(old, optional))

    def test_the_committed_description_is_compatible_with_itself(self):
        import check_compatibility

        spec = yaml.safe_load((ROOT / check_compatibility.OPENAPI).read_text(encoding="utf-8"))
        self.assertEqual([], check_compatibility.openapi_breaks(spec, spec))


class EventCompatibility(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.files = {path.name: json.loads(path.read_text(encoding="utf-8"))
                     for path in (ROOT / "contracts/events").glob("*.schema.json")}

    def breaks(self, change):
        import check_compatibility

        changed = copy.deepcopy(self.files)
        change(changed)
        return check_compatibility.event_breaks(self.files, changed)

    def test_unchanged_schemas_have_no_breaks(self):
        self.assertEqual([], self.breaks(lambda files: None))

    def test_additions_are_allowed(self):
        def new_type(files):
            envelope = files["envelope.schema.json"]
            envelope["properties"]["type"]["enum"].append("SomethingNew")
            envelope["allOf"].append({"if": {"required": ["type"], "properties": {"type": {"const": "SomethingNew"}}},
                                      "then": {}})
            files["SomethingNew.schema.json"] = {"type": "object"}

        self.assertEqual([], self.breaks(new_type))
        self.assertEqual([], self.breaks(
            lambda files: files["TransferRecorded.schema.json"].update({"description": "Words."})))

    def test_any_other_change_to_a_published_schema_is_reported(self):
        changes = {
            "schema removed": lambda f: f.pop("TransferRecorded.schema.json"),
            "property added": lambda f: f["TransferRecorded.schema.json"]["properties"].update({"x": {}}),
            "property removed": lambda f: f["TransferRecorded.schema.json"]["properties"].pop("transferId"),
            "event type removed": lambda f: f["envelope.schema.json"]["properties"]["type"]["enum"].pop(),
            "rule removed": lambda f: f["envelope.schema.json"]["allOf"].pop(),
            "stream added": lambda f: f["envelope.schema.json"]["properties"]["streamId"]["enum"].append("other"),
            "rule added for an existing type": lambda f: f["envelope.schema.json"]["allOf"].append(
                {"if": {"properties": {"type": {"const": "TransferRecorded"}}}, "then": {"required": ["x"]}}),
            "pattern loosened": lambda f: f["common.schema.json"]["$defs"]["amount"].update({"pattern": ".*"}),
        }
        for name, change in changes.items():
            with self.subTest(name):
                self.assertNotEqual([], self.breaks(change))


if __name__ == "__main__":
    unittest.main()
