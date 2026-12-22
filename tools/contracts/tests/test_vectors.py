"""The shared test vectors must follow the rules in docs/architecture/data-representation.md."""

import hashlib
import json
import pathlib
import struct
import sys
import unittest
import uuid

ROOT = pathlib.Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "tools/contracts"))

VECTORS = ROOT / "contracts/vectors"
MAX_AMOUNT = 2**256 - 1


def load(name):
    return json.loads((VECTORS / name).read_text(encoding="utf-8"))


class IdVectors(unittest.TestCase):
    def test_namespace_and_names_give_the_pinned_uuids(self):
        ids = load("ids.json")
        namespace = uuid.uuid5(uuid.NAMESPACE_URL, "urn:trustgraph:chain:v1")
        self.assertEqual(ids["namespace"], str(namespace))
        self.assertGreaterEqual(len(ids["uuid5"]), 2)
        for vector in ids["uuid5"]:
            self.assertEqual(vector["uuid"], str(uuid.uuid5(namespace, vector["name"])), vector["name"])

    def test_id_order_differs_between_rfc_bytes_and_dotnet_default_bytes(self):
        order = load("ids.json")["idOrder"]
        ids = [uuid.UUID(text) for text in order["rfc"]]
        self.assertEqual(ids, sorted(ids, key=lambda i: i.bytes))
        # .NET Guid.ToByteArray() reverses the first three fields, as bytes_le does.
        wrong = sorted(ids, key=lambda i: i.bytes_le)
        self.assertEqual([str(i) for i in wrong], order["dotnetToByteArray"])
        self.assertNotEqual(order["rfc"], order["dotnetToByteArray"])


class GraphHashVector(unittest.TestCase):
    def test_encoding_and_digest(self):
        vector = load("hashes.json")["graphHash"]

        def raw(identifier):
            return uuid.UUID(identifier).bytes

        data = b"TGGRAPH1" + struct.pack("<I", len(vector["marks"]))
        for mark in vector["marks"]:
            data += struct.pack("<IIQ", mark["streamCode"], 0, mark["version"])
        data += struct.pack("<Q", len(vector["edges"]))
        for edge in vector["edges"]:
            data += b"".join(raw(edge[k]) for k in ("transferId", "sourceId", "destinationId", "assetId"))
            data += struct.pack("<QQqQIIQII", int(edge["lo"]), int(edge["hi"]), edge["occurredAtUs"],
                                edge["blockNumber"], edge["transactionIndex"], edge["logIndex"],
                                edge["chainId"], edge["flags"], 0)
        data += struct.pack("<Q", len(vector["intervals"]))
        for interval in vector["intervals"]:
            data += raw(interval["transferId"])
            to_version = 2**64 - 1 if interval["toVersion"] is None else interval["toVersion"]
            data += struct.pack("<IIQQ", interval["streamCode"], 0, interval["fromVersion"], to_version)
        data += struct.pack("<Q", 0)
        self.assertEqual(data.hex(), vector["preimageHex"])
        self.assertEqual(hashlib.sha256(data).hexdigest(), vector["sha256"])


class AmountVectors(unittest.TestCase):
    def test_each_amount_splits_into_the_engine_form(self):
        vectors = load("amounts.json")["amounts"]
        values = [int(v["value"]) for v in vectors]
        for required in (0, 1, 2**128 - 1, 2**128, 2**128 + 5, MAX_AMOUNT):
            self.assertIn(required, values)
        for vector in vectors:
            value = int(vector["value"])
            self.assertLessEqual(value, MAX_AMOUNT)
            out_of_range = value >= 2**128
            stored = 0 if out_of_range else value
            self.assertEqual(vector["outOfRange"], out_of_range, value)
            self.assertEqual(int(vector["lo"]), stored % 2**64, value)
            self.assertEqual(int(vector["hi"]), stored // 2**64, value)


class HashVectors(unittest.TestCase):
    def check(self, name):
        from canonical import canonical_bytes

        vectors = load("hashes.json")[name]
        self.assertTrue(vectors, name)
        for vector in vectors:
            data = canonical_bytes(vector["input"])
            self.assertEqual(data.decode("utf-8"), vector["canonical"])
            self.assertEqual(hashlib.sha256(data).hexdigest(), vector["sha256"])

    def test_content_hash(self):
        self.check("contentHash")

    def test_request_hash(self):
        self.check("requestHash")

    def test_watermark_token(self):
        from canonical import watermark_token

        vector = load("hashes.json")["watermarkToken"]
        self.assertEqual(watermark_token(vector["epoch"], vector["positions"]), vector["base64url"])


class CanonicalForm(unittest.TestCase):
    def test_keys_are_sorted_and_whitespace_is_removed(self):
        from canonical import canonical_bytes

        self.assertEqual(canonical_bytes({"b": None, "a": "é\n"}), '{"a":"é\\n","b":null}'.encode("utf-8"))

    def test_numbers_with_a_fraction_are_refused(self):
        from canonical import canonical_bytes

        with self.assertRaises(ValueError):
            canonical_bytes({"a": 1.5})


if __name__ == "__main__":
    unittest.main()
