"""Contracts written separately must still say the same thing."""

import json
import pathlib
import re
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[3]
HEADER = (ROOT / "engine/include/trustgraph/tg.h").read_text(encoding="utf-8")
SQL = (ROOT / "contracts/sql/001_core.sql").read_text(encoding="utf-8")


def proto():
    return (ROOT / "contracts/proto/trustgraph/v1/graph_query.proto").read_text(encoding="utf-8")


def proto_enum(name):
    body = re.search(r"enum %s \{(.*?)\}" % name, proto(), re.S).group(1)
    return {key: int(value) for key, value in re.findall(r"(\w+) = (\d+);", body)}


def header_values(prefix):
    return {name: int(value) for name, value in re.findall(r"%s(\w+) = (\d+)" % prefix, HEADER)}


def columns(table):
    body = re.search(r"CREATE TABLE %s \((.*?)\);\n" % table, SQL, re.S).group(1)
    return set(re.findall(r"(?:^|, )\s*([a-z_]+) (?:uuid|text|numeric|timestamptz|bytea|bigint|integer|smallint)", body, re.M))


def snake(name):
    return re.sub(r"(?<!^)(?=[A-Z])", "_", name).lower()


class ProtoMatchesHeader(unittest.TestCase):
    def check(self, enum, prefix, header_prefix):
        values = proto_enum(enum)
        self.assertEqual(values.pop(f"{prefix}UNSPECIFIED"), 0)
        self.assertEqual({k[len(prefix):]: v for k, v in values.items()}, header_values(header_prefix))

    def test_streams(self):
        self.check("Stream", "STREAM_", "TG_STREAM_")

    def test_directions(self):
        self.check("Direction", "DIRECTION_", "TG_DIR_")

    def test_path_modes(self):
        self.check("PathMode", "PATH_MODE_", "TG_PATH_")

    def test_limit_kinds_name_the_same_limits(self):
        kinds = proto_enum("LimitKind")
        kinds.pop("LIMIT_KIND_UNSPECIFIED")
        bits = header_values("TG_HIT_")
        self.assertEqual([k[len("LIMIT_KIND_"):] for k in sorted(kinds, key=kinds.get)], sorted(bits, key=bits.get))


class EventsMatchTheDatabase(unittest.TestCase):
    def fields(self, definition):
        schema = json.loads((ROOT / "contracts/events/common.schema.json").read_text(encoding="utf-8"))
        return schema["$defs"][definition]["properties"]

    def test_every_transfer_field_has_a_column(self):
        renamed = {"transferId": "id", "amountBaseUnits": "amount", "transactionHash": "tx_hash"}
        fields = dict(self.fields("chainTransfer"))
        chain = fields.pop("chain")["properties"]
        for field in [*fields, *chain, "reversesTransferId"]:
            with self.subTest(field):
                self.assertIn(renamed.get(field, snake(field)), columns("transfers"))

    def test_every_relationship_field_has_a_column(self):
        for field in self.fields("relationship"):
            with self.subTest(field):
                self.assertIn({"observationId": "id"}.get(field, snake(field)), columns("relationship_observations"))


def openapi():
    import yaml

    return yaml.safe_load((ROOT / "contracts/openapi/trustgraph.v1.yaml").read_text(encoding="utf-8"))


def message_fields(name):
    body = re.search(r"message %s \{(.*?)\n\}" % name, proto(), re.S).group(1)
    return set(re.findall(r"(\w+) = \d+;", body))


class GraphAnswersCanCrossGrpc(unittest.TestCase):
    """api builds every REST graph answer from a gRPC reply, so each field needs a source there."""

    MESSAGES = {"GraphEdge": "Edge", "EdgePosition": "ChainPosition", "GraphNode": "Node", "ResultInfo": "ResultInfo"}
    RENAMED = {"occurredAt": "occurred_at_us", "limitsApplied": "limits_hit"}
    DERIVED = {"watermarkToken"}  # api computes it from the watermark

    def test_every_rest_field_has_a_grpc_field(self):
        schemas = openapi()["components"]["schemas"]
        for schema, message in self.MESSAGES.items():
            for name in schemas[schema]["properties"]:
                if name not in self.DERIVED:
                    with self.subTest(f"{schema}.{name}"):
                        self.assertIn(self.RENAMED.get(name, snake(name)), message_fields(message))
        for name in schemas["ResultInfo"]["properties"]["coverage"]["properties"]:
            with self.subTest(f"coverage.{name}"):
                self.assertIn(snake(name), message_fields("Coverage"))

    def test_a_graph_edge_uses_the_position_without_hashes(self):
        edge = openapi()["components"]["schemas"]["GraphEdge"]["properties"]
        self.assertEqual(edge["chain"]["$ref"], "#/components/schemas/EdgePosition")


class RequestsMatchTheDatabase(unittest.TestCase):
    TABLES = {"EntityCreate": "entities", "AccountCreate": "accounts", "RelationshipCreate": "relationship_observations",
              "TransferCreate": "transfers"}
    RENAMED = {"amountBaseUnits": "amount"}
    # A receipt names an event or an import batch (ingestion_receipts_has_event), so only these have one.
    WITH_RECEIPT = {"/api/v1/relationships", "/api/v1/transfers", "/api/v1/transfers/batch",
                    "/api/v1/transfers/{transferId}/reversals"}
    # These have a unique (source_system, external_id), so a retry under a new key must have an answer.
    WITH_EXTERNAL_ID = ("/api/v1/accounts", "/api/v1/transfers", "/api/v1/transfers/{transferId}/reversals")

    def test_every_request_field_has_a_column(self):
        schemas = openapi()["components"]["schemas"]
        for schema, table in self.TABLES.items():
            for name in schemas[schema]["properties"]:
                with self.subTest(f"{schema}.{name}"):
                    self.assertIn(self.RENAMED.get(name, snake(name)), columns(table))

    def test_every_created_record_says_who_created_it(self):
        for table in self.TABLES.values():
            with self.subTest(table):
                self.assertLessEqual({"ingested_by"}, columns(table))

    def test_a_receipt_is_promised_exactly_where_one_can_exist(self):
        spec = openapi()
        for path, item in spec["paths"].items():
            for status, response in item.get("post", {}).get("responses", {}).items():
                if status.startswith("2"):
                    reference = response["content"]["application/json"]["schema"]["$ref"]
                    schema = spec["components"]["schemas"][reference.rsplit("/", 1)[1]]
                    with self.subTest(f"{path} {status}"):
                        self.assertEqual("receiptId" in schema["required"], path in self.WITH_RECEIPT)

    def test_a_retry_under_a_new_key_is_documented(self):
        paths = openapi()["paths"]
        for path in self.WITH_EXTERNAL_ID:
            with self.subTest(path):
                self.assertLessEqual({"200", "409"}, set(paths[path]["post"]["responses"]))

    def test_an_account_naming_an_unknown_entity_is_documented(self):
        self.assertIn("422", openapi()["paths"]["/api/v1/accounts"]["post"]["responses"])


class EveryConflictHasAGuard(unittest.TestCase):
    """A 409 the API promises must be backed by something the database refuses."""

    GUARDS = {
        "IDEMPOTENCY_KEY_REUSED": "PRIMARY KEY (client_id, key)",
        "EXTERNAL_ID_CONFLICT": "UNIQUE (source_system, external_id)",
        "ALREADY_REVERSED": "reverses_transfer_id uuid UNIQUE",
        "NOT_REVERSIBLE": "transfers_reversal_target",
        "ALREADY_SUPERSEDED": "supersedes_id uuid UNIQUE",
    }

    def test_each_conflict_code_has_its_guard(self):
        import yaml

        spec = yaml.safe_load((ROOT / "contracts/openapi/trustgraph.v1.yaml").read_text(encoding="utf-8"))
        codes = set(spec["components"]["schemas"]["ConflictCode"]["enum"])
        self.assertEqual(codes, set(self.GUARDS))
        for code, guard in self.GUARDS.items():
            with self.subTest(code):
                self.assertIn(guard, SQL)


if __name__ == "__main__":
    unittest.main()
